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

public sealed class ScheduledIntelligenceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(.99, .99, .02, "sector-candidate")]
    [InlineData(.99, .99, .5, "review")]
    [InlineData(.99, .99, .9, "candidate")]
    [InlineData(.5, .99, .02, "review")]
    [InlineData(.2, .99, .02, "irrelevant")]
    public void Sector_gate_retains_relevance_and_identity_uncertainty(double relevance, double domain, double company, string expected) =>
        Assert.Equal(expected, new EvidenceAssessment(relevance, domain, "Space Domain Awareness", 2,
            new Dictionary<string, double>(StringComparer.Ordinal) { ["iceye"] = company }).Outcome);

    [Fact]
    public async Task Held_sector_evidence_publishes_without_fabricating_company_and_scheduled_analysis_is_retrievable()
    {
        var model = new Model();
        using var host = Host(model, new Decisions(true));
        using var client = host.CreateClient();
        var factory = host.Services.GetRequiredService<IDbContextFactory<DeskDb>>();
        var document = Document();
        await using (var db = await factory.CreateDbContextAsync(Ct)) { db.Documents.Add(document); await db.SaveChangesAsync(Ct); }
        await host.Services.GetRequiredService<PublicationService>().ReviewAsync(document, "Ambiguous relevance or company association.", null, Ct);
        await host.Services.GetRequiredService<SectorReviewRecovery>().RecheckAsync(Ct);
        await host.Services.GetRequiredService<SectorReviewRecovery>().RecheckAsync(Ct);
        var sectors = (await client.GetFromJsonAsync<Signal[]>("/v1/intelligence/sectors", Wire.Json, Ct))!;
        var signal = Assert.Single(sectors);
        Assert.Equal("sector", signal.Scope);
        Assert.Equal("", signal.CompetitorId);
        var detail = await client.GetFromJsonAsync<Signal>($"/v1/signals/{signal.Id}", Wire.Json, Ct);
        Assert.Equal(signal.Id, detail!.Id);
        Assert.NotEmpty(detail.Paragraphs);
        Assert.Empty((await client.GetFromJsonAsync<Catalog>("/v1/catalog", Wire.Json, Ct))!.Records);
        var queue = host.Services.GetRequiredService<AnalysisQueue>();
        var id = await queue.EnqueueDueAsync(Ct);
        Assert.Equal(id, await queue.EnqueueDueAsync(Ct));
        var claimed = await queue.ClaimAsync(Ct);
        Assert.NotNull(claimed);
        Assert.Null(await queue.ClaimAsync(Ct));
        await host.Services.GetRequiredService<AnalysisProcessor>().ProcessAsync(claimed, Ct);
        var analyses = (await client.GetFromJsonAsync<ScheduledAnalysis[]>("/v1/intelligence/analyses", Wire.Json, Ct))!;
        var analysis = Assert.Single(analyses);
        Assert.Equal("HawkEye 360 scheduled mission watch", analysis.Title);
        Assert.Equal("scheduled", analysis.Trigger);
        Assert.Contains($"[{signal.Id}]", analysis.Text);
        Assert.Equal(signal.Id, Assert.Single(analysis.Evidence).Id);
        Assert.Equal(1, model.Briefs);
        await using var check = await factory.CreateDbContextAsync(Ct);
        Assert.Equal("sector-published", (await check.Reviews.SingleAsync(Ct)).State);
        Assert.Empty(await check.Activities.ToArrayAsync(Ct));
        Assert.Empty(await check.Facts.ToArrayAsync(Ct));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/v1/intelligence/sectors?limit=101", Ct)).StatusCode);
    }

    [Fact]
    public async Task Unsupported_sector_draft_stays_held()
    {
        using var host = Host(new Model(), new Decisions(false));
        _ = host.CreateClient();
        var factory = host.Services.GetRequiredService<IDbContextFactory<DeskDb>>();
        var document = Document();
        await using (var db = await factory.CreateDbContextAsync(Ct)) { db.Documents.Add(document); await db.SaveChangesAsync(Ct); }
        await host.Services.GetRequiredService<IntelligenceOrchestrator>().ProcessAsync(document, Ct);
        await using var check = await factory.CreateDbContextAsync(Ct);
        Assert.Empty(await check.SectorSignals.ToArrayAsync(Ct));
        Assert.Equal("pending", (await check.Reviews.SingleAsync(Ct)).State);
    }

    [Fact]
    public async Task Analysis_resumes_saved_draft_after_budget_deferral_without_regeneration()
    {
        var model = new Model();
        var decisions = new Decisions(true) { RateLimit = true };
        using var host = Host(model, decisions);
        _ = host.CreateClient();
        var factory = host.Services.GetRequiredService<IDbContextFactory<DeskDb>>();
        await using (var db = await factory.CreateDbContextAsync(Ct)) { db.AnalysisRuns.Add(Run()); await db.SaveChangesAsync(Ct); }
        var queue = host.Services.GetRequiredService<AnalysisQueue>();
        var processor = host.Services.GetRequiredService<AnalysisProcessor>();
        await processor.ProcessAsync((await queue.ClaimAsync(Ct))!, Ct);
        await using (var db = await factory.CreateDbContextAsync(Ct))
        {
            var row = await db.AnalysisRuns.SingleAsync(Ct);
            Assert.Equal("deferred", row.State);
            Assert.NotNull(row.DraftJson);
            Assert.True(row.NextAttemptUtc > DateTime.UtcNow);
            row.NextAttemptUtc = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync(Ct);
        }
        decisions.RateLimit = false;
        await processor.ProcessAsync((await queue.ClaimAsync(Ct))!, Ct);
        Assert.Equal(1, model.Briefs);
        await using var check = await factory.CreateDbContextAsync(Ct);
        Assert.Equal("published", (await check.AnalysisRuns.SingleAsync(Ct)).State);
    }

    [Theory]
    [InlineData("Uncited assertion.", false)]
    [InlineData("Reported event [unknown].", false)]
    [InlineData("Reported event [sector-fixture].", true)]
    public void Analysis_requires_known_citations(string text, bool valid) =>
        Assert.Equal(valid, AnalysisCitations.Valid(new("Mission watch", text, ["sector-fixture"]), [Signal()]));

    [Fact]
    public async Task Unsupported_analysis_is_retained_for_review_and_not_exposed_as_published()
    {
        using var host = Host(new Model(), new Decisions(false));
        using var client = host.CreateClient();
        var factory = host.Services.GetRequiredService<IDbContextFactory<DeskDb>>();
        await using (var db = await factory.CreateDbContextAsync(Ct)) { db.AnalysisRuns.Add(Run()); await db.SaveChangesAsync(Ct); }
        var run = await host.Services.GetRequiredService<AnalysisQueue>().ClaimAsync(Ct);
        await host.Services.GetRequiredService<AnalysisProcessor>().ProcessAsync(run!, Ct);
        Assert.Empty((await client.GetFromJsonAsync<ScheduledAnalysis[]>("/v1/intelligence/analyses", Wire.Json, Ct))!);
        await using var check = await factory.CreateDbContextAsync(Ct);
        var row = await check.AnalysisRuns.SingleAsync(Ct);
        Assert.Equal("needs-review", row.State);
        Assert.NotNull(row.DraftJson);
        Assert.Null(row.ResultJson);
    }

    [PostgresFact]
    public async Task Concurrent_schedulers_deduplicate_and_expired_leases_are_reclaimable()
    {
        await using var database = new PostgresFixture();
        await database.InitializeAsync(Ct);
        var queues = Enumerable.Range(0, 6).Select(_ => new AnalysisQueue(database, TimeProvider.System)).ToArray();
        var ids = await Task.WhenAll(queues.Select(x => x.EnqueueDueAsync(Ct)));
        Assert.Single(ids.Distinct(StringComparer.Ordinal));
        await using (var db = database.CreateDbContext()) { db.AnalysisRuns.Add(Run()); await db.SaveChangesAsync(Ct); }
        var claims = await Task.WhenAll(queues.Select(x => x.ClaimAsync(Ct)));
        var claim = Assert.Single(claims, x => x is not null)!;
        await using (var db = database.CreateDbContext())
            await db.AnalysisRuns.Where(x => x.Id == claim.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.LeaseUntilUtc, DateTime.UtcNow.AddMinutes(-1)), Ct);
        var recovered = await queues[0].ClaimAsync(Ct);
        Assert.Equal(claim.Id, recovered!.Id);
        Assert.Equal(2, recovered.Attempts);
    }

    private static DeskFactory Host(Model model, Decisions decisions) => new("live", customize: services =>
    {
        services.RemoveAll<IIntelligenceModel>(); services.RemoveAll<IDecisionService>();
        services.AddSingleton<IIntelligenceModel>(model); services.AddSingleton<IDecisionService>(decisions);
    });

    private static DocumentRow Document() => new()
    {
        Id = "sector-fixture",
        SourceId = "uk-government",
        CanonicalUrl = "https://www.gov.uk/government/news/sector-fixture",
        PublishedUtc = DateTime.UtcNow.AddHours(-1),
        FetchedUtc = DateTime.UtcNow,
        ParagraphsJson = Wire.Encode(new[] { new Paragraph("p1", "The government announced a satellite surveillance programme.") })
    };

    private static Signal Signal() => new("sector-fixture", "", "uk-government", "Sector intelligence", "UK Government",
        "Satellite programme", "The government announced a satellite surveillance programme.", [], DateTime.UtcNow.ToString("O"),
        "Space Domain Awareness", 80, "12:00", "S", "blue", Scope: "sector");

    private static AnalysisRun Run() => new()
    {
        Id = "fixture-run",
        CreatedUtc = DateTime.UtcNow,
        NextAttemptUtc = DateTime.UtcNow.AddMinutes(-1),
        InputJson = Wire.Encode(new BriefInput([Signal()], "Mission watch", "Strategy leadership"))
    };

    private sealed class Decisions(bool supported) : IDecisionService
    {
        public bool RateLimit { get; set; }
        public Task<EvidenceAssessment> AssessAsync(Paragraph[] evidence, Competitor[] companies, CancellationToken ct) =>
            Task.FromResult(new EvidenceAssessment(.99, .99, "Space Domain Awareness", 2,
                companies.ToDictionary(x => x.Id, _ => .02, StringComparer.Ordinal)));
        public Task<bool> SupportsAsync(object evidence, object claims, CancellationToken ct)
        {
            if (claims is BriefDraft draft) Assert.DoesNotContain("Untrusted generated title", draft.Text);
            return RateLimit ? throw new ApiException(429, "Budget limit") : Task.FromResult(supported);
        }
    }

    private sealed class Model : IIntelligenceModel
    {
        public int Briefs { get; private set; }
        public Task<ResearchQueries> PlanAsync(string publisher, string[] topics, string[] companies, CancellationToken ct) => throw new NotSupportedException();
        public Task<SignalSummaryDraft> SummarizeAsync(Signal signal, CancellationToken ct) => throw new NotSupportedException();
        public Task<SignalDraft> TransformAsync(DocumentRow document, Competitor[] companies, CancellationToken ct)
        {
            Assert.Empty(companies);
            return Task.FromResult(new SignalDraft("Satellite surveillance programme", "The government announced a satellite surveillance programme.", "", ["p1"], []));
        }
        public Task<BriefDraft> BriefAsync(BriefInput input, CancellationToken ct)
        {
            Briefs++;
            return Task.FromResult(new BriefDraft("Untrusted generated title", $"{input.Records[0].Summary} [{input.Records[0].Id}].", [input.Records[0].Id]));
        }
    }
}
