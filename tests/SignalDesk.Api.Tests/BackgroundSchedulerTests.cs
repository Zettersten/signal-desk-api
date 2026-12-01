using System.Net.Http.Json;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using SignalDesk.Api.AI;
using SignalDesk.Api.Configuration;
using SignalDesk.Api.Contracts;
using SignalDesk.Api.Data;
using SignalDesk.Api.Ingestion;

namespace SignalDesk.Api.Tests;

[Collection("Queue")]
public sealed class BackgroundSchedulerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTimeOffset Start = new(2026, 11, 30, 0, 10, 0, TimeSpan.Zero);

    [PostgresFact]
    public async Task Hosted_timers_collect_publish_and_analyse_without_enqueue_calls()
    {
        await using var database = new PostgresFixture();
        await database.InitializeAsync(Ct);
        var clock = new SchedulerTestClock(Start);
        var providers = new OfflineProviders(clock);
        await ConfigureSourcesAsync(database, clock);
        using var host = Host(database, clock, providers);
        using var client = host.CreateClient();
        await clock.Ready.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        await using (var db = database.CreateDbContext())
        {
            Assert.Empty(await db.Runs.ToArrayAsync(Ct));
            Assert.Empty(await db.AnalysisRuns.ToArrayAsync(Ct));
        }
        clock.Advance(TimeSpan.FromMinutes(1));
        await EventuallyAsync(database, async db => await db.Jobs.CountAsync(x => x.IsComplete && x.State == "succeeded", Ct) == 1 &&
            await db.AnalysisRuns.AnyAsync(Ct));
        await using (var db = database.CreateDbContext())
        {
            var run = await db.Runs.SingleAsync(Ct);
            Assert.Equal("iceye", run.SourceId);
            Assert.Equal("succeeded", run.State);
            Assert.Equal(1, run.Published);
            Assert.Equal(run.JobTrackingId, (await db.Jobs.SingleAsync(Ct)).TrackingID);
            Assert.Single(await db.Signals.ToArrayAsync(Ct));
            Assert.True((await db.Sources.SingleAsync(x => x.Id == "iceye", Ct)).NextDueUtc > clock.GetUtcNow().UtcDateTime);
        }
        clock.Advance(TimeSpan.FromMinutes(1));
        await EventuallyAsync(database, async db => await db.AnalysisRuns.AllAsync(x => x.State == "skipped" || x.State == "published", Ct));
        await using (var db = database.CreateDbContext()) Assert.Single(await db.Runs.ToArrayAsync(Ct));
        clock.Advance(TimeSpan.FromHours(6));
        await EventuallyAsync(database, async db => await db.AnalysisRuns.AnyAsync(x => x.Id == "mission-v2-2026113006" &&
            (x.State == "published" || x.State == "skipped"), Ct) && await db.Runs.CountAsync(x => x.State == "succeeded", Ct) == 2);
        var analyses = await client.GetFromJsonAsync<ScheduledAnalysis[]>("/v1/intelligence/analyses", Wire.Json, Ct);
        var analysis = Assert.Single(analyses!);
        Assert.Equal("scheduled", analysis.Trigger);
        Assert.Contains($"[{Assert.Single(analysis.Evidence).Id}]", analysis.Text);
        Assert.Equal(1, providers.Briefs);
        clock.Advance(TimeSpan.FromHours(6));
        await EventuallyAsync(database, async db => await db.AnalysisRuns.AnyAsync(x => x.Id == "mission-v2-2026113012" && x.State == "skipped", Ct));
        Assert.Equal(1, providers.Briefs);
    }

    [PostgresFact]
    public async Task Disabled_hosted_workers_do_not_create_timers_or_execute_due_work()
    {
        await using var database = new PostgresFixture();
        await database.InitializeAsync(Ct);
        var clock = new SchedulerTestClock(Start);
        var providers = new OfflineProviders(clock);
        await ConfigureSourcesAsync(database, clock);
        using var host = Host(database, clock, providers, enabled: false);
        _ = host.CreateClient();
        foreach (var service in host.Services.GetServices<IHostedService>().OfType<BackgroundService>()
            .Where(x => x is CollectionScheduler or AnalysisScheduler))
            await service.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        clock.Advance(TimeSpan.FromDays(2));
        Assert.Equal(0, clock.TimerCount);
        await using var db = database.CreateDbContext();
        Assert.Empty(await db.Runs.ToArrayAsync(Ct));
        Assert.Empty(await db.AnalysisRuns.ToArrayAsync(Ct));
        Assert.Equal(0, providers.Fetches);
        Assert.Equal(0, providers.Briefs);
    }

    [PostgresFact]
    public async Task Restarted_worker_recovers_expired_analysis_lease_and_reuses_persisted_draft()
    {
        await using var database = new PostgresFixture();
        await database.InitializeAsync(Ct);
        var clock = new SchedulerTestClock(Start);
        var providers = new OfflineProviders(clock);
        var evidence = Signal(clock);
        await using (var db = database.CreateDbContext())
        {
            db.AnalysisRuns.Add(new()
            {
                Id = "interrupted",
                CreatedUtc = Start.UtcDateTime.AddHours(-1),
                State = "running",
                Attempts = 1,
                NextAttemptUtc = Start.UtcDateTime.AddHours(-1),
                LeaseUntilUtc = Start.UtcDateTime.AddSeconds(30),
                InputJson = Wire.Encode(new BriefInput([evidence], "Mission watch", "Strategy leadership")),
                DraftJson = Wire.Encode(new BriefDraft("Saved draft", $"{evidence.Summary} [{evidence.Id}].", [evidence.Id]))
            });
            db.AnalysisRuns.Add(new()
            {
                Id = "deferred",
                CreatedUtc = Start.UtcDateTime,
                State = "deferred",
                NextAttemptUtc = Start.UtcDateTime.AddDays(1),
                InputJson = "not ready to execute"
            });
            await db.SaveChangesAsync(Ct);
        }
        using var host = Host(database, clock, providers);
        using var client = host.CreateClient();
        await clock.Ready.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        clock.Advance(TimeSpan.FromMinutes(1));
        await EventuallyAsync(database, async db => await db.AnalysisRuns.AnyAsync(x => x.Id == "interrupted" && x.State == "published", Ct));
        await using var check = database.CreateDbContext();
        Assert.Equal(2, (await check.AnalysisRuns.SingleAsync(x => x.Id == "interrupted", Ct)).Attempts);
        Assert.Equal("deferred", (await check.AnalysisRuns.SingleAsync(x => x.Id == "deferred", Ct)).State);
        Assert.Equal(0, providers.Briefs);
        Assert.Single((await client.GetFromJsonAsync<ScheduledAnalysis[]>("/v1/intelligence/analyses", Wire.Json, Ct))!);
    }

    [PostgresFact]
    public async Task Persisted_collection_job_is_discovered_on_startup_without_a_new_enqueue_signal()
    {
        await using var database = new PostgresFixture();
        await database.InitializeAsync(Ct);
        var clock = new SchedulerTestClock(Start);
        var providers = new OfflineProviders(clock);
        await ConfigureSourcesAsync(database, clock);
        var run = new CollectionRun { SourceId = "iceye", CreatedUtc = DateTime.UtcNow.AddMinutes(-15), State = "running" };
        var job = new CollectSource(run.Id).CreateJob<JobRecord>(expireOn: DateTime.UtcNow.AddDays(1));
        job.ExecuteAfter = DateTime.UtcNow.AddMinutes(-15);
        job.DequeueAfter = DateTime.UtcNow.AddMinutes(-1);
        job.State = "running";
        run.JobTrackingId = job.TrackingID;
        await using (var db = database.CreateDbContext())
        {
            // Future source schedule ensures that only the persisted queue record can trigger this run.
            await db.Sources.Where(x => x.Id == "iceye").ExecuteUpdateAsync(s =>
                s.SetProperty(x => x.NextDueUtc, Start.UtcDateTime.AddDays(1)), Ct);
            db.Runs.Add(run); db.Jobs.Add(job); await db.SaveChangesAsync(Ct);
        }
        using var host = Host(database, clock, providers);
        _ = host.CreateClient();
        await EventuallyAsync(database, async db => await db.Jobs.AnyAsync(x => x.TrackingID == job.TrackingID && x.IsComplete, Ct));
        await using var check = database.CreateDbContext();
        Assert.Equal("succeeded", (await check.Runs.SingleAsync(Ct)).State);
        Assert.Single(await check.Signals.ToArrayAsync(Ct));
        Assert.Single(await check.Jobs.ToArrayAsync(Ct));
    }

    [PostgresFact]
    public async Task Failing_source_is_backed_off_while_other_automatically_queued_sources_complete()
    {
        await using var database = new PostgresFixture();
        await database.InitializeAsync(Ct);
        var clock = new SchedulerTestClock(Start);
        var providers = new OfflineProviders(clock) { FailIceye = true };
        await ConfigureSourcesAsync(database, clock);
        await using (var db = database.CreateDbContext())
        {
            var healthy = await db.Sources.SingleAsync(x => x.Id == "unseenlabs", Ct);
            healthy.Approved = true; healthy.Kind = "rss"; healthy.Url = "https://unseenlabs.com/feed/";
            healthy.NextDueUtc = Start.UtcDateTime.AddMinutes(-1);
            await db.SaveChangesAsync(Ct);
        }
        using var host = Host(database, clock, providers);
        _ = host.CreateClient();
        await clock.Ready.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        clock.Advance(TimeSpan.FromMinutes(1));
        await EventuallyAsync(database, async db => await db.Runs.AnyAsync(x => x.SourceId == "iceye" && x.State == "retry", Ct) &&
            await db.Runs.AnyAsync(x => x.SourceId == "unseenlabs" && x.State == "succeeded", Ct));
        await using var check = database.CreateDbContext();
        var failed = await check.Runs.SingleAsync(x => x.SourceId == "iceye", Ct);
        var job = await check.Jobs.SingleAsync(x => x.TrackingID == failed.JobTrackingId, Ct);
        Assert.False(job.IsComplete);
        Assert.Equal(1, job.Attempts);
        Assert.True(job.ExecuteAfter > DateTime.UtcNow);
        Assert.Equal(job.ExecuteAfter, job.DequeueAfter);
        Assert.Equal(2, await check.Runs.CountAsync(Ct));
    }

    private static async Task ConfigureSourcesAsync(PostgresFixture database, TimeProvider clock)
    {
        await using var db = database.CreateDbContext();
        var due = await db.Sources.SingleAsync(x => x.Id == "iceye", Ct);
        due.Approved = true; due.AllowArticleCapture = true; due.Kind = "rss"; due.Url = "https://iceye.com/feed/";
        due.IntervalMinutes = 60; due.NextDueUtc = clock.GetUtcNow().UtcDateTime.AddMinutes(-1);
        var future = await db.Sources.SingleAsync(x => x.Id == "spire", Ct);
        future.Approved = true; future.NextDueUtc = clock.GetUtcNow().UtcDateTime.AddDays(2);
        var disabled = await db.Sources.SingleAsync(x => x.Id == "blacksky", Ct);
        disabled.Approved = false; disabled.NextDueUtc = clock.GetUtcNow().UtcDateTime.AddDays(-1);
        await db.SaveChangesAsync(Ct);
    }

    private static HostedDeskFactory Host(PostgresFixture database, SchedulerTestClock clock, OfflineProviders providers, bool enabled = true) =>
        new(database, "live", enabled, services =>
        {
            services.RemoveAll<TimeProvider>(); services.AddSingleton<TimeProvider>(clock);
            services.RemoveAll<IIntelligenceModel>(); services.AddSingleton<IIntelligenceModel>(providers);
            services.RemoveAll<ISearchService>(); services.AddSingleton<ISearchService>(providers);
            services.RemoveAll<IDecisionService>(); services.AddSingleton<IDecisionService>(providers);
            services.RemoveAll<ISourceFetcher>(); services.AddSingleton<ISourceFetcher>(providers);
        });

    private static async Task EventuallyAsync(PostgresFixture database, Func<DeskDb, Task<bool>> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        while (true)
        {
            timeout.Token.ThrowIfCancellationRequested();
            await using var db = database.CreateDbContext();
            if (await condition(db)) return;
            await Task.Delay(25, timeout.Token);
        }
    }

    private static Signal Signal(TimeProvider clock) => new("fixture", "iceye", "iceye", "ICEYE", "ICEYE",
        "ICEYE radar satellite", "ICEYE launched a radar satellite for commercial imagery customers.", [],
        clock.GetUtcNow().ToString("O"), "Earth Observation", 80, "00:00", "I", "blue");

    private sealed class OfflineProviders(TimeProvider clock) : IIntelligenceModel, ISearchService, IDecisionService, ISourceFetcher
    {
        private int briefs;
        private int fetches;
        public int Briefs => Volatile.Read(ref briefs);
        public int Fetches => Volatile.Read(ref fetches);
        public bool FailIceye { get; init; }
        public Task<FetchedPage> FetchAsync(string address, string approvedUrl, CancellationToken ct)
        {
            Interlocked.Increment(ref fetches);
            if (string.Equals(address, "https://unseenlabs.com/feed/", StringComparison.Ordinal))
                return Task.FromResult(new FetchedPage("<rss><channel/></rss>", "application/rss+xml"));
            Assert.StartsWith("https://iceye.com/", address);
            if (FailIceye) throw new ApiException(503, "Fixture source outage");
            return Task.FromResult(address.EndsWith("/feed/", StringComparison.Ordinal)
                ? new FetchedPage("<rss><channel><item><title>Satellite launch</title><link>https://iceye.com/news/fixture</link></item></channel></rss>", "application/rss+xml")
                : new FetchedPage($"<meta property='article:published_time' content='{clock.GetUtcNow().AddHours(-1):O}'/><article><p>ICEYE launched a radar satellite for commercial imagery customers.</p></article>", "text/html"));
        }
        public Task<ResearchQueries> PlanAsync(string publisher, string[] topics, string[] companies, CancellationToken ct) => throw new NotSupportedException("RSS fixture must not plan search.");
        public Task<SearchResult> SearchAsync(string[] queries, string[] domains, DateTime since, CancellationToken ct) => throw new NotSupportedException("RSS fixture must not search.");
        public Task<SignalDraft> TransformAsync(DocumentRow document, Competitor[] companies, CancellationToken ct) =>
            Task.FromResult(new SignalDraft("ICEYE radar satellite", Signal(clock).Summary, "iceye", [Wire.Decode<Paragraph[]>(document.ParagraphsJson)[0].Id], []));
        public Task<BriefDraft> BriefAsync(BriefInput input, CancellationToken ct)
        {
            Interlocked.Increment(ref briefs);
            return Task.FromResult(new BriefDraft("Mission watch", $"{input.Records[0].Summary} [{input.Records[0].Id}].", [input.Records[0].Id]));
        }
        public Task<EvidenceAssessment> AssessAsync(Paragraph[] evidence, Competitor[] companies, CancellationToken ct) =>
            Task.FromResult(new EvidenceAssessment(.99, .99, "Earth Observation", 2,
                companies.ToDictionary(x => x.Id, x => string.Equals(x.Id, "iceye", StringComparison.Ordinal) ? .99 : .02, StringComparer.Ordinal)));
        public Task<SignalSummaryDraft> SummarizeAsync(Signal signal, CancellationToken ct) => throw new NotSupportedException("Summary fixture must not run.");
        public Task<bool> SupportsAsync(object evidence, object claims, CancellationToken ct) => Task.FromResult(true);
    }
}
