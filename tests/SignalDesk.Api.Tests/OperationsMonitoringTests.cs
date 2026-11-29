using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SignalDesk.Api.Configuration;
using SignalDesk.Api.Data;
using SignalDesk.Api.Monitoring;

namespace SignalDesk.Api.Tests;

public sealed class OperationsMonitoringTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTime Now = new(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);

    [PostgresFact]
    public async Task Snapshot_distinguishes_failures_stale_leases_deferrals_and_superseded_runs()
    {
        await using var database = new PostgresFixture();
        await database.InitializeAsync("live", Ct);
        await using var db = database.CreateDbContext();
        db.Runs.AddRange(
            new() { SourceId = "failed", State = "failed", CreatedUtc = Now.AddHours(-1) },
            new() { SourceId = "superseded", State = "failed", CreatedUtc = Now.AddHours(-2) },
            new() { SourceId = "superseded", State = "succeeded", CreatedUtc = Now.AddHours(-1) },
            new() { SourceId = "historical", State = "failed", CreatedUtc = Now.AddDays(-2) },
            new() { SourceId = "missing-job", State = "queued", CreatedUtc = Now.AddHours(-1) });
        db.Jobs.AddRange(
            Job("pending", Now.AddHours(-1), Now.AddHours(-1)),
            Job("running", Now.AddHours(-1), Now.AddMinutes(3)),
            Job("running", Now.AddHours(-1), Now.AddMinutes(-6)),
            Job("deferred", Now.Date.AddDays(1), Now.Date.AddDays(1)),
            Job("retry", Now.AddMinutes(-1), Now.AddMinutes(-1)),
            Job("succeeded", Now.AddHours(-1), Now.AddHours(-1), complete: true));
        await db.SaveChangesAsync(Ct);
        var snapshot = await Reader(database).ReadAsync(Ct);
        Assert.True(snapshot.DatabaseAvailable);
        Assert.Equal(1, snapshot.FailedRuns);
        Assert.Equal(3, snapshot.StaleJobs);
        Assert.Equal(0, snapshot.ProviderErrors);
    }

    [PostgresFact]
    public async Task Budget_counts_utc_reservations_including_failed_and_authorized_retries()
    {
        await using var database = new PostgresFixture();
        await database.InitializeAsync("live", Ct);
        await using var db = database.CreateDbContext();
        db.AiExecutions.AddRange(
            new() { Provider = "openai", Operation = "transform", Status = "complete", CreatedUtc = Now, ReservedUsd = 1 },
            new() { Provider = "openai", Operation = "brief", Status = "retry-authorized", CreatedUtc = Now.AddHours(-1), ReservedUsd = 1 },
            new() { Provider = "perplexity", Operation = "search", Status = "failed-or-unknown", CreatedUtc = Now.AddMinutes(-6), ReservedUsd = 2, Units = 8 },
            new() { Provider = "typesafe", Status = "dispatched", CreatedUtc = Now.AddMinutes(-2), ReservedUsd = 0 },
            new() { Provider = "typesafe", Status = "reserved", CreatedUtc = Now.AddDays(-1), ReservedUsd = 10 },
            new() { Provider = "typesafe", Status = "complete", CreatedUtc = Now.Date.AddDays(1), ReservedUsd = 10 });
        await db.SaveChangesAsync(Ct);
        var snapshot = await Reader(database).ReadAsync(Ct);
        Assert.Equal(4, snapshot.ReservedUsd);
        Assert.Equal(80, snapshot.BudgetPercent);
        Assert.Equal(80, snapshot.SearchPercent);
        Assert.Equal(10, snapshot.DocumentPercent);
        Assert.Equal(80, snapshot.MaximumLimitPercent);
        Assert.Equal(1, snapshot.ProviderErrors);
        Assert.Equal(2, snapshot.UnresolvedExecutions);
        await db.AiExecutions.Where(x => x.Status == "failed-or-unknown").ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "retry-authorized"), Ct);
        var reconciled = await Reader(database).ReadAsync(Ct);
        Assert.Equal(4, reconciled.ReservedUsd);
        Assert.Equal(0, reconciled.ProviderErrors);
        Assert.Equal(1, reconciled.UnresolvedExecutions);
    }

    [Fact]
    public void Unavailable_database_is_explicit_and_zero_limits_do_not_divide_by_zero()
    {
        var reader = new OperationsSnapshotReader(new UnavailableDeskFactory(), Options.Create(new DeskOptions()), new FixedClock());
        var snapshot = reader.Unavailable();
        Assert.False(snapshot.DatabaseAvailable);
        Assert.Equal(0, snapshot.MaximumLimitPercent);
        Assert.Equal(Now, snapshot.ObservedUtc);
    }

    private static OperationsSnapshotReader Reader(IDbContextFactory<DeskDb> database) => new(database,
        Options.Create(new DeskOptions { EnableCollectors = true, DailyBudgetUsd = 5, DailySearchQueries = 10, DailyDocuments = 10 }), new FixedClock());

    private static JobRecord Job(string state, DateTime execute, DateTime dequeue, bool complete = false) => new()
    {
        TrackingID = Guid.NewGuid(),
        State = state,
        ExecuteAfter = execute,
        DequeueAfter = dequeue,
        ExpireOn = Now.AddDays(1),
        IsComplete = complete
    };

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(Now);
    }
}
