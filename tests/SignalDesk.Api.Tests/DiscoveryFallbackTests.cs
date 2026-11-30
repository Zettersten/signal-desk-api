using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SignalDesk.Api.AI;
using SignalDesk.Api.Configuration;
using SignalDesk.Api.Contracts;
using SignalDesk.Api.Data;
using SignalDesk.Api.Ingestion;

namespace SignalDesk.Api.Tests;

public sealed class DiscoveryFallbackTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Newsroom_discovery_extracts_same_publisher_articles_without_navigation_or_invented_dates()
    {
        var hits = NewsroomDiscovery.Parse("""
            <header><a href="/newsroom/press-releases/navigation">Navigation menu announcement</a></header>
            <main><a href="/newsroom/press-releases/satellite-launch?utm_source=index"><h2>ICEYE announces a new satellite launch</h2></a>
            <a href="/newsroom/press-releases/satellite-launch">ICEYE announces a new satellite launch</a>
            <a href="https://attacker.example/newsroom/fake">Unapproved external article with a convincing title</a>
            <a href="/newsroom">Read all of the latest company announcements</a>
            <a href="/company/careers">Explore all of our career opportunities</a></main>
            """, "https://iceye.com/newsroom", "https://iceye.com");
        var hit = Assert.Single(hits);
        Assert.Equal("https://iceye.com/newsroom/press-releases/satellite-launch", hit.Url);
        Assert.Null(hit.Date);
    }

    [Fact]
    public void Bounded_queries_rotate_and_include_broad_mission_search_without_generation()
    {
        var first = DiscoveryQueries.Build("ICEYE", ["SAR", "Government contracts"], new DateTime(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc));
        var next = DiscoveryQueries.Build("ICEYE", ["SAR", "Government contracts"], new DateTime(2026, 11, 30, 6, 0, 0, DateTimeKind.Utc));
        Assert.Equal(2, first.Length);
        Assert.Contains("ICEYE", first[0]);
        Assert.NotEqual(first[1], next[1], StringComparer.Ordinal);
        Assert.All(first, q => Assert.InRange(q.Length, 1, 500));
    }

    [Fact]
    public async Task Received_invalid_response_retains_metadata_cost_and_blocks_identical_paid_replay_without_uncertainty()
    {
        using var host = new DeskFactory("live");
        _ = host.CreateClient();
        var factory = host.Services.GetRequiredService<IDbContextFactory<DeskDb>>();
        var ledger = new AiLedger(factory, Options.Create(new DeskOptions { Mode = "live", EnableLiveAi = true, DailyBudgetUsd = 5 }), TimeProvider.System);
        var calls = 0;
        Task<int> Call(CancellationToken _) { calls++; throw new RejectedProviderResponse("invalid-json", "response-fixture", "hash", 30, 10); }
        var first = await Assert.ThrowsAsync<ApiException>(() => ledger.ExecuteAsync("openai", "plan", "fixture", new { input = 1 }, .25m, Call, Ct));
        var second = await Assert.ThrowsAsync<ApiException>(() => ledger.ExecuteAsync("openai", "plan", "fixture", new { input = 1 }, .25m, Call, Ct));
        Assert.Equal(422, first.Status); Assert.Equal(422, second.Status); Assert.Equal(1, calls);
        await using var db = await factory.CreateDbContextAsync(Ct);
        var row = await db.AiExecutions.SingleAsync(Ct);
        Assert.Equal("response-rejected", row.Status);
        Assert.Equal("response-fixture", row.RequestId);
        Assert.Equal("invalid-json", row.ErrorCode);
        Assert.Equal("hash", row.ResponseSha256);
        Assert.Equal(.25m, row.ReservedUsd);
        Assert.Equal(30, row.InputTokens);
    }
}
