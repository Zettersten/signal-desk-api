using Microsoft.EntityFrameworkCore;
using SignalDesk.Api.AI;
using SignalDesk.Api.Configuration;
using SignalDesk.Api.Contracts;
using SignalDesk.Api.Data;

namespace SignalDesk.Api.Ingestion;

public sealed class SourceCollector(
    IDbContextFactory<DeskDb> factory, ISearchService search,
    ISourceFetcher fetcher, IntelligenceOrchestrator orchestrator, PublicationService publication, TimeProvider clock, ArticleImages images)
{
    public async Task CollectAsync(Guid runId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var run = await db.Runs.SingleAsync(x => x.Id == runId, ct);
        var source = await db.Sources.Include(x => x.Publisher).SingleAsync(x => x.Id == run.SourceId, ct);
        if (!source.Approved) throw new ApiException(400, "Source is disabled.");
        run.State = "running";
        run.Error = null;
        run.DiscoveryMethod = null;
        run.DiscoveryError = null;
        source.LastAttemptUtc = clock.GetUtcNow().UtcDateTime;
        var publishedBefore = await DocumentIdsAsync(db, source.Id, "published", ct);
        var reviewBefore = await DocumentIdsAsync(db, source.Id, "review", ct);
        run.Step = "evaluating-captured";
        await db.SaveChangesAsync(ct);
        try
        {
            await EvaluatePendingAsync(source, db, ct);
            var discoveryFailure = await DiscoverAndStoreAsync(run, source, db, ct);
            await ProcessBatchAsync(run, source, db, ct);
            if (discoveryFailure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(discoveryFailure).Throw();
        }
        finally
        {
            run.Published += (await DocumentIdsAsync(db, source.Id, "published", ct)).Except(publishedBefore, StringComparer.Ordinal).Count();
            run.Reviewed += (await DocumentIdsAsync(db, source.Id, "review", ct)).Except(reviewBefore, StringComparer.Ordinal).Count();
            await db.SaveChangesAsync(ct);
        }
        run.Step = "finished";
        run.State = "succeeded";
        run.FinishedUtc = clock.GetUtcNow().UtcDateTime;
        source.LastSuccessUtc = run.FinishedUtc;
        source.ConsecutiveFailures = 0;
        source.LastError = null;
        source.NextDueUtc = run.FinishedUtc.Value.Add(SourceSchedule.Interval(source));
        source.Status = run.Failed > 0 ? "partial" : source.AllowArticleCapture ? "collected" : "indexed-only";
        await db.SaveChangesAsync(ct);
    }

    private async Task<Exception?> DiscoverAndStoreAsync(CollectionRun run, SourceRow source, DeskDb db, CancellationToken ct)
    {
        run.Step = "discovering";
        await db.SaveChangesAsync(ct);
        try
        {
            var discoveries = await DiscoverAsync(run, source, ct);
            await StoreDiscoveriesAsync(discoveries, run, source, db, ct);
            return null;
        }
        catch (Exception error) when (Recoverable(error, ct) || error is System.Xml.XmlException)
        {
            run.DiscoveryError = Failure(error);
            run.Error = "Discovery unavailable; stored backlog processed where possible.";
            return error;
        }
    }

    private async Task<SearchResult> DiscoverAsync(CollectionRun run, SourceRow source, CancellationToken ct)
    {
        if (source.Kind is "rss" or "newsroom")
        {
            try
            {
                var page = await fetcher.FetchAsync(source.Url, source.Publisher.Website, ct);
                var hits = string.Equals(source.Kind, "rss", StringComparison.Ordinal) ? SafeFetcher.ParseFeed(page.Text.TrimStart()) :
                    NewsroomDiscovery.Parse(page.Text, source.Url, source.Publisher.Website);
                if (hits.Length > 0 || string.Equals(source.Kind, "rss", StringComparison.Ordinal))
                { run.DiscoveryMethod = source.Kind; return new($"{source.Kind}-{run.Id}", hits); }
                run.DiscoveryError = "Direct source returned no article links; used bounded search fallback.";
            }
            catch (Exception error) when (Recoverable(error, ct) || error is System.Xml.XmlException)
            { run.DiscoveryError = Failure(error); }
        }
        var now = clock.GetUtcNow().UtcDateTime;
        var queries = DiscoveryQueries.Build(source.Publisher.Name, Wire.Decode<string[]>(source.Publisher.TopicsJson), now);
        var since = source.LastSuccessUtc?.AddDays(-2) ?? now.AddDays(-source.LookbackDays);
        if (since < now.AddDays(-source.LookbackDays)) since = now.AddDays(-source.LookbackDays);
        var result = await search.SearchAsync(queries, [new Uri(source.Publisher.Website).IdnHost], since, ct);
        run.DiscoveryMethod = source.Kind is "rss" or "newsroom" ? "search-fallback" : "search";
        return result;
    }

    private static string Failure(Exception error) => error is ApiException api ? $"HTTP {api.Status}: {api.Message}" : error.GetType().Name;

    private async Task StoreDiscoveriesAsync(SearchResult results, CollectionRun run, SourceRow source, DeskDb db, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var position = 0;
        foreach (var hit in results.Results.Take(50))
        {
            Uri uri;
            try { uri = SafeFetcher.Validate(hit.Url, source.Publisher.Website); }
            catch (ApiException) { run.Skipped++; continue; }
            var canonical = SourceSchedule.CanonicalUrl(uri);
            var id = CatalogStore.Hash(source.Id + canonical);
            if (await db.SearchHits.FindAsync([id], ct) is not null) continue;
            var date = ArticlePublicationDate.Parse(hit.Date).Date;
            db.SearchHits.Add(new()
            {
                Id = id,
                SourceId = source.Id,
                Url = canonical,
                RequestId = results.Id,
                Title = hit.Title,
                Snippet = hit.Snippet,
                Date = hit.Date,
                DiscoveredUtc = now.AddTicks(-position++),
                State = SourceSchedule.IsListing(uri) ? "indexed-listing" : date < now.AddDays(-source.LookbackDays)
                    ? "outside-lookback" : source.AllowArticleCapture ? "discovered" : "indexed-only"
            });
            run.Discovered++;
        }
        // Persist the entire discovery batch before provider calls, so restarts do not lose candidates.
        await db.SaveChangesAsync(ct);
    }

    private async Task ProcessBatchAsync(CollectionRun run, SourceRow source, DeskDb db, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var candidates = source.AllowArticleCapture ? await db.SearchHits.Where(x => x.SourceId == source.Id &&
            (x.State == "discovered" || x.State == "retry" || x.State == "indexed-only") &&
            (x.NextAttemptUtc == null || x.NextAttemptUtc <= now))
            .OrderByDescending(x => x.DiscoveredUtc).Take(200).ToArrayAsync(ct) : [];
        var hits = candidates.OrderByDescending(x => ArticlePublicationDate.Parse(x.Date).Date ?? x.DiscoveredUtc)
            .Take(source.MaxDocumentsPerRun).ToArray();
        run.Step = "processing";
        run.Total = hits.Length;
        run.Processed = 0;
        await db.SaveChangesAsync(ct);
        foreach (var hit in hits)
        {
            ct.ThrowIfCancellationRequested();
            try { await ProcessHitAsync(hit, source, db, ct); }
            catch (ApiException error) when (error.Status == 429) { throw; }
            catch (Exception error) when (Recoverable(error, ct))
            {
                hit.Attempts++;
                hit.Error = error is ApiException api ? $"HTTP {api.Status}" : error.GetType().Name;
                hit.State = hit.Attempts >= 3 || error is ApiException { Status: 400 or 422 } ? "quarantined" : "retry";
                hit.NextAttemptUtc = now.AddMinutes(Math.Pow(2, hit.Attempts) * 15);
                run.Failed++;
                run.Error = "Some articles could not be processed; inspect discoveries for retry/quarantine details.";
            }
            hit.LastCheckedUtc = clock.GetUtcNow().UtcDateTime;
            run.Processed++;
            await db.SaveChangesAsync(ct);
        }
    }

    private async Task ProcessHitAsync(SearchHitRow hit, SourceRow source, DeskDb db, CancellationToken ct)
    {
        if (SourceSchedule.IsListing(new Uri(hit.Url))) { hit.State = "indexed-listing"; return; }
        var existing = await db.Documents.Where(x => x.SourceId == source.Id && x.CanonicalUrl == hit.Url)
            .OrderByDescending(x => x.FetchedUtc).FirstOrDefaultAsync(ct);
        if (existing is not null && existing.State is "published" or "review" or "irrelevant") { hit.State = "processed"; return; }
        var content = await fetcher.FetchAsync(hit.Url, source.Publisher.Website, ct);
        if (!content.MediaType.Contains("html", StringComparison.OrdinalIgnoreCase)) { hit.State = "unsupported-content"; return; }
        var document = SafeFetcher.ParseArticle(content.Text, source.Id, hit.Url, hit.Title, clock.GetUtcNow().UtcDateTime);
        if (document.PublishedUtc is null && (hit.RequestId.StartsWith("rss-", StringComparison.Ordinal) || hit.RequestId.StartsWith("feed-", StringComparison.Ordinal)))
        {
            var feedDate = ArticlePublicationDate.Parse(hit.Date);
            document.PublishedUtc = feedDate.Date;
            document.DatePrecision = feedDate.Precision;
        }
        var saved = await db.Documents.FindAsync([document.Id], ct);
        if (saved is null) { db.Documents.Add(document); saved = document; }
        else if (saved.PublishedUtc is null && document.PublishedUtc is not null)
        { saved.PublishedUtc = document.PublishedUtc; saved.DatePrecision = document.DatePrecision; }
        await db.SaveChangesAsync(ct);
        if (saved.PublishedUtc < clock.GetUtcNow().UtcDateTime.AddDays(-source.LookbackDays))
        { saved.State = "outside-lookback"; hit.State = "outside-lookback"; return; }
        if (string.Equals(saved.State, "captured", StringComparison.Ordinal))
        {
            await images.CaptureAsync(saved, content, source.Publisher.Website, ct);
            await EvaluateAsync(saved, ct);
        }
        hit.Error = null;
        hit.State = "processed";
    }

    private async Task EvaluatePendingAsync(SourceRow source, DeskDb db, CancellationToken ct)
    {
        var pending = await db.Documents.Where(x => x.SourceId == source.Id && x.State == "captured")
            .OrderByDescending(x => x.FetchedUtc).Take(source.MaxDocumentsPerRun).ToArrayAsync(ct);
        foreach (var document in pending) await EvaluateAsync(document, ct);
    }

    private async Task EvaluateAsync(DocumentRow document, CancellationToken ct)
    {
        try { await orchestrator.ProcessAsync(document, ct); }
        catch (System.ClientModel.ClientResultException error) when (error.Status == 429)
        { throw new ApiException(429, "Provider rate limit; collection deferred."); }
        catch (ApiException error) when (error.Status is 400 or 409 or 422 or 503)
        {
            await publication.ReviewAsync(document, error.Status == 409
                ? "A provider execution needs reconciliation before this evidence can be retried."
                : "Evidence/provider evaluation could not complete; inspect the execution ledger before retrying.", null, ct);
        }
        catch (Exception error) when (error is System.ClientModel.ClientResultException or HttpRequestException or TimeoutException)
        {
            await publication.ReviewAsync(document, $"Provider evaluation failed ({error.GetType().Name}); reconcile before retrying.", null, ct);
        }
    }

    private static bool Recoverable(Exception error, CancellationToken ct) => error is ApiException or HttpRequestException or TimeoutException ||
        error is OperationCanceledException && !ct.IsCancellationRequested;

    private static async Task<HashSet<string>> DocumentIdsAsync(DeskDb db, string sourceId, string state, CancellationToken ct) =>
        (await db.Documents.Where(x => x.SourceId == sourceId && x.State == state).Select(x => x.Id).ToArrayAsync(ct))
        .ToHashSet(StringComparer.Ordinal);
}
