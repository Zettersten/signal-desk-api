using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SignalDesk.Api.AI;
using SignalDesk.Api.Configuration;
using SignalDesk.Api.Contracts;
using SignalDesk.Api.Data;
using SignalDesk.Api.Ingestion;

namespace SignalDesk.Api.Tests;

public sealed class CollectionResilienceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("2026-11-20", "day", "2026-11-20T00:00:00Z")]
    [InlineData("2026-11-20T12:15:00+02:00", "instant", "2026-11-20T10:15:00Z")]
    [InlineData("2026-11-20T12:15:00", "day", "2026-11-20T00:00:00Z")]
    [InlineData("Fri, 20 Nov 2026 10:15:00 +0000", "instant", "2026-11-20T10:15:00Z")]
    public void Publication_dates_preserve_explicit_precision(string raw, string precision, string expected)
    {
        var date = ArticlePublicationDate.Parse(raw);
        Assert.Equal(precision, date.Precision);
        Assert.Equal(DateTimeOffset.Parse(expected, System.Globalization.CultureInfo.InvariantCulture).UtcDateTime, date.Date);
    }

    [Fact]
    public void Json_ld_published_date_survives_script_removal_and_ignores_modified_date()
    {
        var document = SafeFetcher.ParseArticle("""
            <script type="application/ld+json">{"@graph":[{"@type":"NewsArticle","datePublished":"2026-11-20","dateModified":"2026-11-29"}]}</script>
            <main><p>ICEYE launched a new radar satellite for commercial imagery customers.</p></main>
            """, "iceye", "https://iceye.com/news", "News", DateTime.UtcNow);
        Assert.Equal("day", document.DatePrecision);
        Assert.Equal(new DateTime(2026, 11, 20, 0, 0, 0, DateTimeKind.Utc), document.PublishedUtc);
        Assert.DoesNotContain("dateModified", document.ParagraphsJson);
    }

    [Fact]
    public void Atom_updated_time_is_not_claimed_as_publication_and_html_is_not_a_feed()
    {
        var hits = SafeFetcher.ParseFeed("""<feed xmlns="http://www.w3.org/2005/Atom"><entry><title>News</title><link href="https://iceye.com/news"/><updated>2026-11-20T12:00:00Z</updated></entry></feed>""");
        Assert.Equal("", hits[0].Date);
        Assert.Throws<ApiException>(() => SafeFetcher.ParseFeed("<html><body>Feed moved</body></html>"));
    }

    [Fact]
    public void Canonical_urls_remove_tracking_but_preserve_content_query()
    {
        Assert.Equal("https://iceye.com/news?id=5", SourceSchedule.CanonicalUrl(new Uri("https://iceye.com/news?id=5&utm_source=test&fbclid=test#section")));
    }

    [Theory]
    [InlineData("https://spacenews.com/author/editor/", true)]
    [InlineData("https://spacenews.com/?eventDisplay=past", true)]
    [InlineData("https://planet.com/pulse/category/stories/page/2/", true)]
    [InlineData("https://ir.spire.com/news-events/press-releases/detail/316/results", false)]
    public void Listing_pages_are_indexed_without_article_analysis(string url, bool listing) =>
        Assert.Equal(listing, SourceSchedule.IsListing(new Uri(url)));

    [Theory]
    [InlineData("search", false)]
    [InlineData("rss", false)]
    [InlineData("newsroom", false)]
    [InlineData("search", true)]
    public async Task Failed_article_does_not_abort_batch_and_repeated_discoveries_are_not_reprocessed(string kind, bool discoveryOutage)
    {
        var fetcher = new FixtureFetcher();
        using var host = new DeskFactory("live", customize: services =>
        {
            services.RemoveAll<ISourceFetcher>();
            services.RemoveAll<ISearchService>();
            services.RemoveAll<IIntelligenceModel>();
            services.RemoveAll<IDecisionService>();
            services.AddSingleton<ISourceFetcher>(fetcher);
            services.AddSingleton<ISearchService>(new FixtureSearch(discoveryOutage));
            services.AddSingleton<IIntelligenceModel, FixtureModel>();
            services.AddSingleton<IDecisionService, FixtureDecisions>();
        });
        using var client = host.CreateClient();
        var factory = host.Services.GetRequiredService<IDbContextFactory<DeskDb>>();
        var first = new CollectionRun { SourceId = "iceye", CreatedUtc = DateTime.UtcNow };
        await using (var db = await factory.CreateDbContextAsync(Ct))
        {
            var source = await db.Sources.SingleAsync(x => x.Id == "iceye", Ct);
            source.Approved = true; source.AllowArticleCapture = true;
            source.Kind = kind;
            if (discoveryOutage) db.SearchHits.AddRange(new[] { "bad", "good" }.Select(path => new SearchHitRow
            { Id = path, SourceId = "iceye", Url = "https://iceye.com/" + path, DiscoveredUtc = DateTime.UtcNow }));
            db.Runs.Add(first);
            await db.SaveChangesAsync(Ct);
        }
        await CollectAsync(host, first.Id, discoveryOutage);
        await using (var db = await factory.CreateDbContextAsync(Ct))
        {
            var run = await db.Runs.SingleAsync(x => x.Id == first.Id, Ct);
            Assert.Equal(discoveryOutage ? "running" : "succeeded", run.State);
            Assert.Equal(1, run.Failed);
            Assert.Equal(1, run.Published);
            Assert.Equal(discoveryOutage ? 0 : 2, run.Discovered);
            Assert.Equal(discoveryOutage ? null : string.Equals(kind, "search", StringComparison.Ordinal) ? "search" : "search-fallback", run.DiscoveryMethod);
            Assert.Equal("quarantined", (await db.SearchHits.SingleAsync(x => x.Url.EndsWith("/bad"), Ct)).State);
        }
        var second = new CollectionRun { SourceId = "iceye", CreatedUtc = DateTime.UtcNow };
        await using (var db = await factory.CreateDbContextAsync(Ct)) { db.Runs.Add(second); await db.SaveChangesAsync(Ct); }
        await CollectAsync(host, second.Id, discoveryOutage);
        Assert.Equal(string.Equals(kind, "search", StringComparison.Ordinal) ? 2 : 4, fetcher.Calls);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/v1/ingestion/runs?sourceId=iceye&limit=2", Ct)).StatusCode);
        Assert.Single((await client.GetFromJsonAsync<System.Text.Json.JsonElement[]>("/v1/discoveries?state=quarantined", Ct))!);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/v1/discoveries?limit=101", Ct)).StatusCode);
    }

    private static async Task CollectAsync(DeskFactory host, Guid id, bool outage)
    {
        if (outage)
            await Assert.ThrowsAsync<ApiException>(() => host.Services.GetRequiredService<SourceCollector>().CollectAsync(id, Ct));
        else await host.Services.GetRequiredService<SourceCollector>().CollectAsync(id, Ct);
    }

    [Fact]
    public async Task Search_fallback_does_not_promote_search_metadata_to_publisher_publication_date()
    {
        using var host = new DeskFactory("live", customize: services =>
        {
            services.RemoveAll<ISourceFetcher>(); services.AddSingleton<ISourceFetcher, UndatedFetcher>();
            services.RemoveAll<ISearchService>(); services.AddSingleton<ISearchService, DatedSearch>();
            services.RemoveAll<IIntelligenceModel>(); services.AddSingleton<IIntelligenceModel, FixtureModel>();
            services.RemoveAll<IDecisionService>(); services.AddSingleton<IDecisionService, FixtureDecisions>();
        });
        _ = host.CreateClient();
        var factory = host.Services.GetRequiredService<IDbContextFactory<DeskDb>>();
        var run = new CollectionRun { SourceId = "iceye", CreatedUtc = DateTime.UtcNow };
        await using (var db = await factory.CreateDbContextAsync(Ct))
        {
            var source = await db.Sources.SingleAsync(x => x.Id == "iceye", Ct);
            source.Approved = true; source.AllowArticleCapture = true; source.Kind = "rss";
            db.Runs.Add(run); await db.SaveChangesAsync(Ct);
        }
        await host.Services.GetRequiredService<SourceCollector>().CollectAsync(run.Id, Ct);
        await using var check = await factory.CreateDbContextAsync(Ct);
        Assert.Equal("search-fallback", (await check.Runs.SingleAsync(Ct)).DiscoveryMethod);
        Assert.Null((await check.Documents.SingleAsync(Ct)).PublishedUtc);
        Assert.Empty(await check.Signals.ToArrayAsync(Ct));
        Assert.Contains("Publication date", (await check.Reviews.SingleAsync(Ct)).Reason);
    }

    private sealed class UndatedFetcher : ISourceFetcher
    {
        public Task<FetchedPage> FetchAsync(string address, string approvedUrl, CancellationToken ct) => Task.FromResult(
            new FetchedPage("<main><p>ICEYE launched a new radar satellite for commercial imagery customers.</p></main>", "text/html"));
    }

    private sealed class DatedSearch : ISearchService
    {
        public Task<SearchResult> SearchAsync(string[] queries, string[] domains, DateTime since, CancellationToken ct) => Task.FromResult(
            new SearchResult("search-fixture", [new("Radar satellite", "https://iceye.com/good", "", DateTime.UtcNow.ToString("O"))]));
    }

    [Fact]
    public async Task Held_evidence_without_generated_proposal_requires_verified_identity_and_audits_correction()
    {
        using var host = new DeskFactory("live", customize: services =>
        {
            services.RemoveAll<IDecisionService>();
            services.AddSingleton<IDecisionService, FixtureDecisions>();
        });
        using var client = host.CreateClient();
        var factory = host.Services.GetRequiredService<IDbContextFactory<DeskDb>>();
        var document = new DocumentRow
        {
            Id = "held",
            SourceId = "iceye",
            CanonicalUrl = "https://iceye.com/held",
            PublishedUtc = DateTime.UtcNow,
            ParagraphsJson = Wire.Encode(new[] { new Paragraph("p1", "ICEYE launched a radar satellite.") })
        };
        await using (var db = await factory.CreateDbContextAsync(Ct))
        { db.Documents.Add(document); await db.SaveChangesAsync(Ct); }
        await host.Services.GetRequiredService<PublicationService>().ReviewAsync(document, "Ambiguous relevance", null, Ct);
        var draft = new SignalDraft("ICEYE satellite", "ICEYE launched a radar satellite.", "spire", ["p1"], []);
        var rejected = await client.PostAsJsonAsync("/v1/review/items/review-held/decision",
            new { accept = true, note = "Reviewed source paragraph for satellite launch.", correctedDraft = draft }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        var accepted = await client.PostAsJsonAsync("/v1/review/items/review-held/decision",
            new { accept = true, note = "Reviewed source paragraph for satellite launch.", correctedDraft = draft with { CompetitorId = "iceye" } }, Ct);
        Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);
        await using var check = await factory.CreateDbContextAsync(Ct);
        var review = await check.Reviews.SingleAsync(Ct);
        Assert.Null(review.ProposalJson);
        Assert.NotNull(review.CorrectedProposalJson);
        Assert.Equal("accepted", review.State);
        Assert.Single(await check.Signals.ToArrayAsync(Ct));
    }

    private sealed class FixtureFetcher : ISourceFetcher
    {
        public int Calls { get; private set; }
        public Task<FetchedPage> FetchAsync(string address, string approvedUrl, CancellationToken ct)
        {
            Calls++;
            if (address.EndsWith("/bad", StringComparison.Ordinal)) throw new ApiException(422, "Fixture access denied");
            return Task.FromResult(new FetchedPage($"<meta property='article:published_time' content='{DateTime.UtcNow.AddHours(-1):O}'><main><p>ICEYE launched a new radar satellite for commercial imagery customers.</p></main>", "text/html"));
        }
    }
    private sealed class FixtureSearch(bool outage) : ISearchService
    {
        public Task<SearchResult> SearchAsync(string[] queries, string[] domains, DateTime since, CancellationToken ct) =>
            outage ? throw new ApiException(503, "Fixture discovery outage") :
            Task.FromResult(new SearchResult("fixture", [new("Unavailable", "https://iceye.com/bad", "", null), new("Radar satellite", "https://iceye.com/good", "", null)]));
    }
    private sealed class FixtureDecisions : IDecisionService
    {
        public Task<EvidenceAssessment> AssessAsync(Paragraph[] evidence, Competitor[] companies, CancellationToken ct) =>
            Task.FromResult(new EvidenceAssessment(.99, .99, "Earth Observation", 2, new Dictionary<string, double>(StringComparer.Ordinal) { ["iceye"] = .99 }));
        public Task<bool> SupportsAsync(object evidence, object claims, CancellationToken ct) => Task.FromResult(true);
    }
    private sealed class FixtureModel : IIntelligenceModel
    {
        public Task<ResearchQueries> PlanAsync(string publisher, string[] topics, string[] companies, CancellationToken ct) => throw new InvalidOperationException("Collection must not require a paid planner.");
        public Task<SignalDraft> TransformAsync(DocumentRow document, Competitor[] companies, CancellationToken ct)
        {
            Assert.Equal("iceye", Assert.Single(companies).Id);
            return Task.FromResult(new SignalDraft("ICEYE radar satellite", "ICEYE launched a new radar satellite for commercial imagery customers.", "iceye", [Wire.Decode<Paragraph[]>(document.ParagraphsJson)[0].Id], []));
        }
        public Task<BriefDraft> BriefAsync(BriefInput input, CancellationToken ct) => throw new InvalidOperationException();
        public Task<SignalSummaryDraft> SummarizeAsync(Signal signal, CancellationToken ct) => throw new InvalidOperationException();
    }
}
