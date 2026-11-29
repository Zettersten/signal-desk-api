using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SignalDesk.Api.AI;
using SignalDesk.Api.Configuration;
using SignalDesk.Api.Contracts;
using SignalDesk.Api.Data;

namespace SignalDesk.Api.Ingestion;

public sealed class SourceCollector(
    IDbContextFactory<DeskDb> factory, ISearchService search, IIntelligenceModel model,
    SafeFetcher fetcher, IntelligenceOrchestrator orchestrator, PublicationService publication, TimeProvider clock)
{
    public async Task CollectAsync(Guid runId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var run = await db.Runs.SingleAsync(x => x.Id == runId, ct);
        var source = await db.Sources.Include(x => x.Publisher).SingleAsync(x => x.Id == run.SourceId, ct);
        if (!source.Approved) throw new ApiException(400, "Source requires rights and access approval.");
        run.State = "running";
        source.LastAttemptUtc = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        var publishedBefore = await DocumentIdsAsync(db, source.Id, "published", ct);
        var reviewBefore = await DocumentIdsAsync(db, source.Id, "review", ct);
        run.Step = "evaluating-captured";
        await db.SaveChangesAsync(ct);
        var pending = await db.Documents.Where(x => x.SourceId == source.Id && x.State == "captured").ToArrayAsync(ct);
        foreach (var doc in pending)
        {
            await RefreshTimestampAsync(doc, source, db, ct);
            await EvaluateAsync(doc, ct);
        }
        run.Step = "discovering";
        await db.SaveChangesAsync(ct);
        var results = await DiscoverAsync(runId, source, db, ct);
        var hits = results.Results.Take(50).ToArray();
        run.Step = "processing";
        run.Total = hits.Length;
        run.Processed = 0;
        await db.SaveChangesAsync(ct);
        foreach (var hit in hits)
        {
            ct.ThrowIfCancellationRequested();
            await ProcessHitAsync(hit, results.Id, run, source, db, ct);
            run.Processed++;
            await db.SaveChangesAsync(ct);
        }
        run.Step = "finalizing";
        await db.SaveChangesAsync(ct);
        await AssignRunCountsAsync(run, source.Id, publishedBefore, reviewBefore, db, ct);
        run.Step = "finished";
        run.State = "succeeded";
        run.FinishedUtc = clock.GetUtcNow().UtcDateTime;
        source.LastSuccessUtc = run.FinishedUtc;
        source.NextDueUtc = run.FinishedUtc.Value.AddHours(string.Equals(source.Kind, "rss") ? 1 : 24);
        source.Status = results.Results.Length == 0 ? "searched-no-results" : source.AllowArticleCapture ? "collected" : "indexed-only";
        await db.SaveChangesAsync(ct);
    }

    private async Task RefreshTimestampAsync(DocumentRow document, SourceRow source, DeskDb db, CancellationToken ct)
    {
        if (document.PublishedUtc is not null || !source.AllowArticleCapture) return;
        var page = await fetcher.FetchAsync(document.CanonicalUrl, source.Publisher.Website, ct);
        var refreshed = SafeFetcher.ParseArticle(page.Text, source.Id, document.CanonicalUrl, document.Title, clock.GetUtcNow().UtcDateTime);
        if (!string.Equals(refreshed.ContentHash, document.ContentHash, StringComparison.Ordinal) || refreshed.PublishedUtc is null) return;
        document.PublishedUtc = refreshed.PublishedUtc;
        document.DatePrecision = refreshed.DatePrecision;
        await db.SaveChangesAsync(ct);
    }

    private async Task<SearchResult> DiscoverAsync(Guid runId, SourceRow source, DeskDb db, CancellationToken ct)
    {
        if (string.Equals(source.Kind, "rss"))
        {
            var page = await fetcher.FetchAsync(source.Url, source.Publisher.Website, ct);
            return new($"feed-{runId}", SafeFetcher.ParseFeed(page.Text));
        }
        var companies = await db.Competitors.OrderBy(x => x.Name).Select(x => x.Name).ToArrayAsync(ct);
        var queries = await model.PlanAsync(source.Publisher.Name, Wire.Decode<string[]>(source.Publisher.TopicsJson), companies, ct);
        var since = (source.LastSuccessUtc ?? clock.GetUtcNow().UtcDateTime.AddDays(-5)).AddDays(-2);
        return await search.SearchAsync(queries.Queries, [new Uri(source.Publisher.Website).IdnHost], since, ct);
    }

    private async Task ProcessHitAsync(SearchHit hit, string requestId, CollectionRun run, SourceRow source,
        DeskDb db, CancellationToken ct)
    {
        Uri uri;
        try { uri = SafeFetcher.Validate(hit.Url, source.Publisher.Website); }
        catch (ApiException) { return; }
        var canonical = new UriBuilder(uri) { Fragment = "" }.Uri.AbsoluteUri;
        var hitId = CatalogStore.Hash(source.Id + canonical);
        var stored = await db.SearchHits.FindAsync([hitId], ct);
        if (stored is not null && string.Equals(stored.State, "processed") &&
            stored.LastCheckedUtc >= clock.GetUtcNow().UtcDateTime.AddHours(-6)) return;
        if (stored is null)
        {
            stored = new()
            {
                Id = hitId,
                SourceId = source.Id,
                Url = canonical,
                Title = hit.Title,
                Snippet = hit.Snippet,
                Date = hit.Date,
                RequestId = requestId,
                DiscoveredUtc = clock.GetUtcNow().UtcDateTime
            };
            db.SearchHits.Add(stored);
        }
        run.Discovered++;
        await db.SaveChangesAsync(ct);
        if (!source.AllowArticleCapture)
        {
            stored.State = "indexed-only";
            await db.SaveChangesAsync(ct);
            return;
        }
        FetchedPage content;
        try { content = await fetcher.FetchAsync(canonical, source.Publisher.Website, ct); }
        catch (ApiException error) when (error.Status is 400 or 422)
        {
            stored.State = "quarantined";
            stored.LastCheckedUtc = clock.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(ct);
            return;
        }
        if (!content.MediaType.Contains("html", StringComparison.OrdinalIgnoreCase))
        {
            stored.State = "unsupported-content";
            await db.SaveChangesAsync(ct);
            return;
        }
        var document = SafeFetcher.ParseArticle(content.Text, source.Id, canonical, hit.Title, clock.GetUtcNow().UtcDateTime);
        var existing = await db.Documents.FindAsync([document.Id], ct);
        if (existing is null)
        {
            db.Documents.Add(document);
            await db.SaveChangesAsync(ct);
            await EvaluateAsync(document, ct);
        }
        else if (string.Equals(existing.State, "captured")) await EvaluateAsync(existing, ct);
        stored.State = "processed";
        stored.LastCheckedUtc = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
    }

    private static async Task<HashSet<string>> DocumentIdsAsync(DeskDb db, string sourceId, string state, CancellationToken ct) =>
        (await db.Documents.Where(x => x.SourceId == sourceId && x.State == state).Select(x => x.Id).ToArrayAsync(ct))
            .ToHashSet(StringComparer.Ordinal);

    // Counts only the documents this run moved into a state, not source totals.
    private static async Task AssignRunCountsAsync(CollectionRun run, string sourceId, HashSet<string> publishedBefore,
        HashSet<string> reviewBefore, DeskDb db, CancellationToken ct)
    {
        var publishedAfter = await DocumentIdsAsync(db, sourceId, "published", ct);
        var reviewAfter = await DocumentIdsAsync(db, sourceId, "review", ct);
        run.Published = publishedAfter.Except(publishedBefore, StringComparer.Ordinal).Count();
        run.Reviewed = reviewAfter.Except(reviewBefore, StringComparer.Ordinal).Count();
    }

    private async Task EvaluateAsync(DocumentRow document, CancellationToken ct)
    {
        try { await orchestrator.ProcessAsync(document, ct); }
        catch (ApiException error) when (error.Status is 400 or 409 or 422)
        {
            await publication.ReviewAsync(document, error.Status == 409
                ? "A provider execution needs reconciliation before this evidence can be retried."
                : "Evidence exceeds validation/context limits; narrow or correct it before retry.", null, ct);
        }
    }
}
