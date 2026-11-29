using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SignalDesk.Api.Contracts;
using SignalDesk.Api.Data;

namespace SignalDesk.Api.Tests;

public sealed class ProfileEnrichmentTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Full_profile_import_is_dry_run_safe_idempotent_and_preserves_live_activity_and_reviews()
    {
        using var host = new DeskFactory("live");
        _ = host.CreateClient();
        var factory = host.Services.GetRequiredService<IDbContextFactory<DeskDb>>();
        var service = host.Services.GetRequiredService<ProfileEnrichment>();
        var catalog = await host.Services.GetRequiredService<CatalogStore>().LoadAsync(Ct);
        var batch = Batch(catalog);
        await using (var db = await factory.CreateDbContextAsync(Ct))
        {
            var company = await db.Competitors.SingleAsync(x => x.Id == "iceye", Ct);
            var original = Wire.Decode<Competitor>(company.ProfileJson);
            company.ProfileJson = Wire.Encode(original with
            {
                Activity = [new("2026-01-01", "Reviewed event", "Preserve me", null)],
                Financials = [new("Revenue", "Reviewed current figure", "USD 99M", "Q3")]
            });
            await db.SaveChangesAsync(Ct);
        }
        var preview = await service.ImportAsync(Wire.Encode(batch), false, Ct);
        Assert.Equal(17, preview.Competitors);
        Assert.Equal(98, preview.Publishers);
        await using (var db = await factory.CreateDbContextAsync(Ct)) Assert.Empty(await db.ProfileRevisions.ToArrayAsync(Ct));
        await service.ImportAsync(Wire.Encode(batch), true, Ct);
        var repeated = await service.ImportAsync(Wire.Encode(batch), true, Ct);
        Assert.Equal(115, repeated.AlreadyApplied);
        Assert.Equal(0, repeated.Competitors);
        await using var check = await factory.CreateDbContextAsync(Ct);
        Assert.Equal(115, await check.ProfileRevisions.CountAsync(Ct));
        var stored = Wire.Decode<Competitor>((await check.Competitors.SingleAsync(x => x.Id == "iceye", Ct)).ProfileJson);
        Assert.Single(stored.Activity);
        Assert.Equal("USD 99M", stored.Financials.Single(x => string.Equals(x.Label, "Revenue", StringComparison.Ordinal)).Value);
        Assert.All(await check.Sources.ToArrayAsync(Ct), source => Assert.False(source.Approved));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ImportAsync(Wire.Encode(batch with
        { Competitors = batch.Competitors.Select(x => x with { Overview = "Changed content" }).ToArray() }), true, Ct));
    }

    [Fact]
    public async Task Incomplete_identity_set_is_rejected_before_any_profile_is_changed()
    {
        using var host = new DeskFactory("live");
        _ = host.CreateClient();
        var catalog = await host.Services.GetRequiredService<CatalogStore>().LoadAsync(Ct);
        var batch = Batch(catalog);
        await Assert.ThrowsAsync<InvalidOperationException>(() => host.Services.GetRequiredService<ProfileEnrichment>()
            .ImportAsync(Wire.Encode(batch with { Publishers = batch.Publishers.Skip(1).ToArray() }), true, Ct));
        await using var check = await host.Services.GetRequiredService<IDbContextFactory<DeskDb>>().CreateDbContextAsync(Ct);
        Assert.Empty(await check.ProfileRevisions.ToArrayAsync(Ct));
    }

    [PostgresFact]
    public async Task Postgres_import_commits_all_revisions_and_preserves_research_on_restart()
    {
        await using var database = new PostgresFixture();
        await database.InitializeAsync("live", Ct);
        using var host = new HostedDeskFactory(database, "live");
        _ = host.CreateClient();
        var catalog = await host.Services.GetRequiredService<CatalogStore>().LoadAsync(Ct);
        var batch = Batch(catalog);
        var service = new ProfileEnrichment(database, TimeProvider.System);
        await service.ImportAsync(Wire.Encode(batch), true, Ct);
        await using var check = database.CreateDbContext();
        await SeedData.InitializeAsync(check, "live", Ct);
        Assert.Equal(115, await check.ProfileRevisions.CountAsync(Ct));
        Assert.All(await check.Competitors.ToArrayAsync(Ct), x =>
            Assert.Equal("fixture", Wire.Decode<Competitor>(x.ProfileJson).Research!.BatchId));
        Assert.Equal(115, (await service.ImportAsync(Wire.Encode(batch), true, Ct)).AlreadyApplied);
    }

    private static ProfileEnrichmentBatch Batch(Catalog catalog)
    {
        var date = DateTime.UtcNow.AddMinutes(-1);
        var evidence = new ProfileEvidence("source", "https://example.com/", "Fixture evidence", date,
            "primary-source", "retrieved", "hash", ["Fixture capability evidence."]);
        var research = new ProfileResearch("fixture", date, "reviewed", "Active", "Adjacent", "Fixture analysis",
            [], [evidence], "https://example.com/logo.png", "https://example.com/icon.png", "Verified fixture");
        return new("fixture", date, catalog.Competitors.Select(x => x with
        {
            Overview = "Fixture sourced profile",
            Research = research,
            Logo = "/media/brands/fixture.png",
            Icon = "/media/brands/fixture.png",
            LogoKind = "official",
            Capabilities = [new("Radar", "Earth Observation", "Core offering", "Radar evidence", evidence.Url, date),
                new("Analytics", "RF Analytics", "Watch", "Analytics evidence", evidence.Url, date)]
        }).ToArray(), catalog.Publishers.Select(x => x with
        {
            Overview = "Fixture publisher",
            Kind = "company",
            Research = research,
            Logo = "/media/brands/fixture.png",
            Icon = "/media/brands/fixture.png",
            LogoKind = "official"
        }).ToArray());
    }
}
