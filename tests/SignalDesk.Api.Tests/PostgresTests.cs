using System.Net;
using System.Net.Http.Json;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SignalDesk.Api.AI;
using SignalDesk.Api.Configuration;
using SignalDesk.Api.Contracts;
using SignalDesk.Api.Data;
using SignalDesk.Api.Ingestion;

namespace SignalDesk.Api.Tests;

[Collection("Queue")]
public sealed class PostgresTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [PostgresFact]
    public async Task Reviewed_correction_preserves_original_and_commits_only_supported_publication()
    {
        await using var database = new PostgresFixture();
        await database.InitializeAsync("live", Ct);
        var original = new PublicationProposal(new("Incorrect proposal", "Unsupported claim", "spire", ["missing"], []),
            new(.9, .9, "Earth Observation", 2, new Dictionary<string, double>(StringComparer.Ordinal) { ["iceye"] = .99 }));
        var publication = new PublicationService(database, TimeProvider.System);
        var document = Document("corrected");
        await using (var db = database.CreateDbContext())
        {
            db.Documents.Add(document);
            await db.SaveChangesAsync(Ct);
        }
        await publication.ReviewAsync(document, "Invalid original proposal", original, Ct);
        using var host = new HostedDeskFactory(database, "live", customize: services =>
        {
            services.RemoveAll<IDecisionService>();
            services.AddSingleton<IDecisionService, SupportedDecisions>();
        });
        using var client = host.CreateClient();
        var corrected = new SignalDraft("ICEYE product", "ICEYE announced a commercial imagery product.", "iceye", ["p1"], []);
        var response = await client.PostAsJsonAsync("/v1/review/items/review-corrected/decision",
            new { accept = true, note = "Corrected to match the exact stored paragraph.", correctedDraft = corrected }, Wire.Json, Ct);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await using var check = database.CreateDbContext();
        var review = await check.Reviews.SingleAsync(Ct);
        Assert.Equal("accepted", review.State);
        Assert.Equal(Wire.Encode(original), review.ProposalJson);
        Assert.NotNull(review.CorrectedProposalJson);
        Assert.Equal("ICEYE product", Wire.Decode<PublicationProposal>(review.CorrectedProposalJson).Draft.Title);
        Assert.Single(await check.Signals.ToArrayAsync(Ct));
        var duplicate = await client.PostAsJsonAsync("/v1/review/items/review-corrected/decision",
            new { accept = true, note = "Duplicate acceptance must be rejected." }, Wire.Json, Ct);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
    }

    [PostgresFact]
    public async Task Hosted_queue_persists_run_and_job_together_and_deduplicates_competing_schedulers()
    {
        await using var database = new PostgresFixture();
        await database.InitializeAsync("live", Ct);
        var planner = new BlockingPlanner();
        using var host = new HostedDeskFactory(database, "live", collectors: true, customize: services =>
        {
            services.RemoveAll<IIntelligenceModel>();
            services.RemoveAll<ISearchService>();
            services.AddSingleton<IIntelligenceModel>(planner);
            services.AddSingleton<ISearchService, EmptySearch>();
        });
        using var client = host.CreateClient();
        await using (var db = database.CreateDbContext())
        {
            await db.Sources.Where(x => x.Id == "iceye").ExecuteUpdateAsync(s => s.SetProperty(x => x.Approved, true), Ct);
        }
        var options = Options.Create(new DeskOptions { Mode = "live", EnableCollectors = true, EnableLiveAi = true });
        var queues = Enumerable.Range(0, 8).Select(_ => new RunQueue(database, options, TimeProvider.System));
        var runs = await Task.WhenAll(queues.Select(queue => queue.EnqueueAsync("iceye", Ct)));
        Assert.Single(runs.Select(run => run.Id).Distinct());
        await using (var db = database.CreateDbContext())
        {
            Assert.Single(await db.Runs.ToArrayAsync(Ct));
            Assert.Single(await db.Jobs.ToArrayAsync(Ct));
        }
        planner.Release.TrySetResult();
        for (var attempt = 0; attempt < 100; attempt++)
        {
            await using var db = database.CreateDbContext();
            if (await db.Runs.AnyAsync(x => x.State == "succeeded", Ct)) return;
            await Task.Delay(50, Ct);
        }
        Assert.Fail("Hosted PostgreSQL queue did not complete.");
    }

    [PostgresFact]
    public async Task Production_serves_persisted_sample_catalog_and_brief_after_restart()
    {
        await using var database = new PostgresFixture();
        await database.InitializeAsync("sample", Ct);
        using (var first = new HostedDeskFactory(database, "sample"))
        using (var client = first.CreateClient())
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready", Ct)).StatusCode);
            var response = await client.GetAsync("/v1/catalog", Ct);
            response.EnsureSuccessStatusCode();
            var catalog = (await response.Content.ReadFromJsonAsync<Catalog>(Wire.Json, Ct))!;
            Assert.Equal(14, catalog.Records.Length);
            using var conditional = new HttpRequestMessage(HttpMethod.Get, "/v1/catalog");
            conditional.Headers.IfNoneMatch.Add(response.Headers.ETag!);
            Assert.Equal(HttpStatusCode.NotModified, (await client.SendAsync(conditional, Ct)).StatusCode);
            var brief = await client.PostAsJsonAsync("/v1/briefs", new BriefInput([catalog.Records[0]], "Summarize evidence", "Strategy leadership", "Summarize"), Wire.Json, Ct);
            brief.EnsureSuccessStatusCode();
        }
        using var restarted = new HostedDeskFactory(database, "sample");
        using var next = restarted.CreateClient();
        var persisted = (await next.GetFromJsonAsync<Catalog>("/v1/catalog", Wire.Json, Ct))!;
        Assert.Equal(14, persisted.Records.Length);
        Assert.Equal(HttpStatusCode.OK, (await next.GetAsync("/health/ready", Ct)).StatusCode);
    }

    [PostgresFact]
    public async Task Migrations_seed_repeatably_and_enforce_dataset_and_unique_evidence()
    {
        await using var factory = new PostgresFixture();
        await factory.InitializeAsync("live", Ct);
        await using var db = factory.CreateDbContext();
        await SeedData.InitializeAsync(db, "live", Ct);
        Assert.Empty(await db.Database.GetPendingMigrationsAsync(Ct));
        Assert.Equal(12, await db.Competitors.CountAsync(Ct));
        Assert.Equal(98, await db.Sources.CountAsync(Ct));
        Assert.Empty(await db.Signals.ToArrayAsync(Ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => SeedData.InitializeAsync(db, "sample", Ct));
        db.ChangeTracker.Clear();
        db.Documents.Add(Document("one"));
        await db.SaveChangesAsync(Ct);
        db.Documents.Add(Document("two"));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
    }

    [PostgresFact]
    public async Task Independent_ledgers_cannot_overreserve_or_repeat_an_ambiguous_call()
    {
        await using var factory = new PostgresFixture();
        await factory.InitializeAsync("live", Ct);
        var options = Options.Create(new DeskOptions { Mode = "live", EnableLiveAi = true, DailyBudgetUsd = .15m });
        var calls = 0;
        async Task<int> Attempt(int input)
        {
            var ledger = new AiLedger(factory, options, TimeProvider.System);
            try
            {
                return await ledger.ExecuteAsync("test", "reserve", "test-model", input, .1m,
                    _ => { Interlocked.Increment(ref calls); return Task.FromResult(200); }, Ct);
            }
            catch (ApiException error) { return error.Status; }
        }
        var results = await Task.WhenAll(Attempt(1), Attempt(2));
        Assert.Contains(200, results);
        Assert.Contains(429, results);
        Assert.Equal(1, calls);
        var ledgerA = new AiLedger(factory, Options.Create(new DeskOptions { Mode = "live", EnableLiveAi = true, DailyBudgetUsd = 10 }), TimeProvider.System);
        var ledgerB = new AiLedger(factory, Options.Create(new DeskOptions { Mode = "live", EnableLiveAi = true, DailyBudgetUsd = 10 }), TimeProvider.System);
        await Assert.ThrowsAsync<TimeoutException>(() => ledgerA.ExecuteAsync<int>("test", "uncertain", "test-model", 3, .1m,
            _ => throw new TimeoutException(), Ct));
        var replay = await Assert.ThrowsAsync<ApiException>(() => ledgerB.ExecuteAsync("test", "uncertain", "test-model", 3, .1m,
            _ => Task.FromResult(1), Ct));
        Assert.Equal(409, replay.Status);
    }

    [PostgresFact]
    public async Task Competing_job_claims_are_exclusive_and_expired_leases_are_recoverable()
    {
        await using var factory = new PostgresFixture();
        await factory.InitializeAsync("live", Ct);
        await using var db = factory.CreateDbContext();
        db.Jobs.Add(new()
        {
            TrackingID = Guid.NewGuid(),
            QueueID = "test",
            PayloadJson = "{}",
            ExecuteAfter = DateTime.UtcNow.AddMinutes(-1),
            ExpireOn = DateTime.UtcNow.AddHours(1),
            DequeueAfter = DateTime.UtcNow.AddMinutes(-1)
        });
        await db.SaveChangesAsync(Ct);
        System.Linq.Expressions.Expression<Func<JobRecord, bool>> match = row => row.QueueID == "test" && !row.IsComplete && row.DequeueAfter <= DateTime.UtcNow;
        var first = new JobStorage(factory);
        var second = new JobStorage(factory);
        var claims = await Task.WhenAll(first.ClaimAsync(match, 1, Ct), second.ClaimAsync(match, 1, Ct));
        Assert.Equal(1, claims.Sum(rows => rows.Count));
        await db.Jobs.ExecuteUpdateAsync(s => s.SetProperty(x => x.DequeueAfter, DateTime.UtcNow.AddSeconds(-1)), Ct);
        Assert.Single(await second.ClaimAsync(match, 1, Ct));
    }

    [PostgresFact]
    public async Task Concurrent_publication_is_atomic_and_idempotent()
    {
        await using var factory = new PostgresFixture();
        await factory.InitializeAsync("live", Ct);
        await using (var db = factory.CreateDbContext())
        {
            db.Documents.Add(Document("publish"));
            await db.SaveChangesAsync(Ct);
        }
        var proposal = new PublicationProposal(new("ICEYE product", "ICEYE announced a commercial imagery product.", "iceye", ["p1"], []),
            new(.99, .99, "Earth Observation", 2, new Dictionary<string, double>(StringComparer.Ordinal) { ["iceye"] = .99 }));
        await Task.WhenAll(new PublicationService(factory, TimeProvider.System).PublishAsync("publish", proposal, false, Ct),
            new PublicationService(factory, TimeProvider.System).PublishAsync("publish", proposal, false, Ct));
        await using var check = factory.CreateDbContext();
        Assert.Single(await check.Signals.ToArrayAsync(Ct));
        Assert.Single(await check.Activities.ToArrayAsync(Ct));
        var catalog = await new CatalogStore(factory, Options.Create(new DeskOptions { Mode = "live" })).LoadAsync(Ct);
        Assert.Single(catalog.Records);
    }

    [PostgresFact]
    public async Task Readiness_checks_migrations_and_dataset_mode()
    {
        await using var factory = new PostgresFixture();
        await factory.InitializeAsync("live", Ct);
        var ready = new DatabaseReadiness(factory, new(true, false, null), Options.Create(new DeskOptions { Mode = "live" }), NullLogger<DatabaseReadiness>.Instance);
        Assert.True(await ready.CheckAsync(Ct));
        var wrong = new DatabaseReadiness(factory, new(true, false, null), Options.Create(new DeskOptions { Mode = "sample" }), NullLogger<DatabaseReadiness>.Instance);
        Assert.False(await wrong.CheckAsync(Ct));
        await using var db = factory.CreateDbContext();
        await db.Dataset.ExecuteDeleteAsync(Ct);
        Assert.False(await ready.CheckAsync(Ct));
    }

    private static DocumentRow Document(string id) => new()
    {
        Id = id,
        SourceId = "iceye",
        CanonicalUrl = "https://iceye.com/" + new string('a', 5000),
        ContentHash = "test-hash",
        Title = "Product announcement",
        PublishedUtc = DateTime.UtcNow.AddHours(-1),
        FetchedUtc = DateTime.UtcNow,
        ParagraphsJson = Wire.Encode(new[] { new Paragraph("p1", "ICEYE announced a commercial imagery product.") })
    };

    private sealed class EmptySearch : ISearchService
    {
        public Task<SearchResult> SearchAsync(string[] queries, string[] domains, DateTime since, CancellationToken ct) =>
            Task.FromResult(new SearchResult("offline-postgres", []));
    }

    private sealed class SupportedDecisions : IDecisionService
    {
        public Task<EvidenceAssessment> AssessAsync(Paragraph[] evidence, Competitor[] companies, CancellationToken ct) => throw new InvalidOperationException("Not used.");
        public Task<bool> SupportsAsync(object evidence, object claims, CancellationToken ct) => Task.FromResult(true);
    }

    private sealed class BlockingPlanner : IIntelligenceModel
    {
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<ResearchQueries> PlanAsync(string publisher, string[] topics, string[] companies, CancellationToken ct)
        {
            await Release.Task.WaitAsync(ct);
            return new(["ICEYE imagery"]);
        }
        public Task<SignalDraft> TransformAsync(DocumentRow document, Competitor[] companies, CancellationToken ct) => throw new InvalidOperationException("Offline test.");
        public Task<BriefDraft> BriefAsync(BriefInput input, CancellationToken ct) => throw new InvalidOperationException("Offline test.");
    }
}
