using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SignalDesk.Api.Configuration;
using SignalDesk.Api.Data;

namespace SignalDesk.Api.Monitoring;

public sealed class OperationsSnapshotReader(IDbContextFactory<DeskDb> factory, IOptions<DeskOptions> options, TimeProvider clock)
{
    public async Task<OperationsSnapshot> ReadAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var failureCutoff = now.AddDays(-1);
        var overdue = now.AddMinutes(-15);
        var leaseGrace = now.AddMinutes(-5);
        var providerCutoff = now.AddMinutes(-15);
        var today = now.Date;
        var tomorrow = today.AddDays(1);
        await using var db = await factory.CreateDbContextAsync(ct);
        var failed = await db.Runs.CountAsync(run =>
            (run.State == "failed" || run.State == "enqueue-failed") &&
            (run.FinishedUtc ?? run.CreatedUtc) >= failureCutoff &&
            !db.Runs.Any(next => next.SourceId == run.SourceId && next.CreatedUtc > run.CreatedUtc && next.State == "succeeded"), ct);
        var stale = await db.Jobs.CountAsync(job => !job.IsComplete && job.ExecuteAfter <= overdue && job.DequeueAfter <= leaseGrace, ct);
        var orphaned = await db.Runs.CountAsync(run =>
            (run.State == "queued" || run.State == "running" || run.State == "retry") && run.CreatedUtc <= overdue &&
            (run.JobTrackingId == null || !db.Jobs.Any(job => job.TrackingID == run.JobTrackingId)), ct);
        failed += await db.AnalysisRuns.CountAsync(x => (x.State == "failed" || x.State == "needs-review") && x.CreatedUtc >= failureCutoff &&
            !db.AnalysisRuns.Any(next => next.CreatedUtc > x.CreatedUtc && next.State == "published"), ct);
        stale += await db.AnalysisRuns.CountAsync(x => (x.State == "queued" || x.State == "retry" || x.State == "running") &&
            x.NextAttemptUtc <= overdue && (x.LeaseUntilUtc == null || x.LeaseUntilUtc <= leaseGrace), ct);
        var providerErrors = await db.AiExecutions.CountAsync(x => (x.Status == "failed-or-unknown" || x.Status == "response-rejected") && x.CreatedUtc >= providerCutoff, ct);
        var unresolved = await db.AiExecutions.CountAsync(x => x.CreatedUtc <= leaseGrace &&
            (x.Status == "reserved" || x.Status == "dispatched" || x.Status == "failed-or-unknown"), ct);
        var usage = await db.AiExecutions.AsNoTracking().Where(x => x.CreatedUtc >= today && x.CreatedUtc < tomorrow)
            .Select(x => new { x.ReservedUsd, x.Provider, x.Operation, x.Units }).ToArrayAsync(ct);
        var desk = options.Value;
        return new(now, true, desk.EnableCollectors, failed, stale + orphaned, providerErrors, unresolved,
            usage.Sum(x => x.ReservedUsd), desk.DailyBudgetUsd,
            usage.Where(x => string.Equals(x.Provider, "perplexity", StringComparison.Ordinal)).Sum(x => x.Units), desk.DailySearchQueries,
            usage.Count(x => string.Equals(x.Operation, "transform", StringComparison.Ordinal)), desk.DailyDocuments);
    }

    public OperationsSnapshot Unavailable()
    {
        var desk = options.Value;
        return new(clock.GetUtcNow().UtcDateTime, false, desk.EnableCollectors, 0, 0, 0, 0,
            0, desk.DailyBudgetUsd, 0, desk.DailySearchQueries, 0, desk.DailyDocuments);
    }
}
