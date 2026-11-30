using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using SignalDesk.Api.Data;
using SignalDesk.Api.Configuration;

namespace SignalDesk.Api.Ingestion;

public sealed class JobStorage(IDbContextFactory<DeskDb> factory) : IJobStorageProvider<JobRecord>
{
    public bool DistributedJobProcessingEnabled => true;

    public async Task StoreJobAsync(JobRecord record, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        db.Jobs.Add(record);
        await db.SaveChangesAsync(ct);
    }

    public async Task<ICollection<JobRecord>> GetNextBatchAsync(PendingJobSearchParams<JobRecord> parameters)
    {
        return await ClaimAsync(parameters.Match, parameters.Limit, parameters.CancellationToken);
    }

    public async Task<ICollection<JobRecord>> ClaimAsync(System.Linq.Expressions.Expression<Func<JobRecord, bool>> match, int limit, CancellationToken ct)
    {
        return await DatabaseTransaction.RunAsync(factory, "job-claims", async (db, token) =>
        {
            var records = await db.Jobs.Where(match).OrderBy(x => x.ExecuteAfter).Take(limit).ToArrayAsync(ct);
            foreach (var record in records)
            {
                record.DequeueAfter = DateTime.UtcNow.AddMinutes(10);
                record.State = "running";
            }
            await db.SaveChangesAsync(ct);
            return (ICollection<JobRecord>)records;
        }, ct);
    }

    public async Task MarkJobAsCompleteAsync(JobRecord record, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.Jobs.Where(x => x.TrackingID == record.TrackingID).ExecuteUpdateAsync(s =>
            s.SetProperty(x => x.IsComplete, true).SetProperty(x => x.State, "succeeded"), ct);
    }

    public async Task CancelJobAsync(Guid trackingId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.Jobs.Where(x => x.TrackingID == trackingId).ExecuteUpdateAsync(s =>
            s.SetProperty(x => x.IsComplete, true).SetProperty(x => x.State, "cancelled"), ct);
    }

    public async Task OnHandlerExecutionFailureAsync(JobRecord record, Exception exception, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var saved = await db.Jobs.SingleAsync(x => x.TrackingID == record.TrackingID, ct);
        var command = ((IJobStorageRecord)saved).GetCommand<CollectSource>();
        var run = await db.Runs.FindAsync([command.RunId], ct);
        var source = run is null ? null : await db.Sources.FindAsync([run.SourceId], ct);
        if (exception is ApiException { Status: 429 })
        {
            saved.ExecuteAfter = DateTime.UtcNow.Date.AddDays(1).AddMinutes(1);
            saved.DequeueAfter = saved.ExecuteAfter;
            saved.ExpireOn = saved.ExecuteAfter.AddDays(7);
            saved.State = "deferred";
            if (run is not null) { run.State = "deferred"; run.Error = "Budget or provider rate limit; deferred until next UTC day."; }
            if (source is not null) { source.Status = "deferred"; source.NextDueUtc = saved.ExecuteAfter; }
            await db.SaveChangesAsync(ct);
            return;
        }
        saved.Attempts++;
        saved.Error = exception is ApiException api ? $"HTTP {api.Status}: {api.Message}" : exception.GetType().Name;
        saved.IsComplete = saved.Attempts >= 3 || exception is ApiException { Status: 409 or 422 };
        saved.State = saved.IsComplete ? "failed" : "retry";
        saved.ExecuteAfter = DateTime.UtcNow.AddMinutes(Math.Pow(2, saved.Attempts));
        saved.DequeueAfter = saved.ExecuteAfter;
        if (run is not null) { run.State = saved.State; run.Error = saved.Error; if (saved.IsComplete) run.FinishedUtc = DateTime.UtcNow; }
        if (source is not null)
        {
            source.ConsecutiveFailures++;
            source.LastError = saved.Error;
            source.Status = saved.IsComplete ? "failed" : "retry";
            source.NextDueUtc = saved.IsComplete ? DateTime.UtcNow.AddHours(Math.Min(24, Math.Pow(2, source.ConsecutiveFailures))) : saved.ExecuteAfter;
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task PurgeStaleJobsAsync(StaleJobSearchParams<JobRecord> parameters)
    {
        await using var db = await factory.CreateDbContextAsync(parameters.CancellationToken);
        await db.Jobs.Where(x => !x.IsComplete && x.ExpireOn <= DateTime.UtcNow).ExecuteUpdateAsync(
            s => s.SetProperty(x => x.IsComplete, true).SetProperty(x => x.State, "expired"),
            parameters.CancellationToken);
        await db.Runs.Where(x => x.JobTrackingId != null && x.State != "succeeded" &&
            db.Jobs.Any(j => j.TrackingID == x.JobTrackingId && j.State == "expired"))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, "failed").SetProperty(x => x.Error, "Job expired; retained for review."),
                parameters.CancellationToken);
    }
}
