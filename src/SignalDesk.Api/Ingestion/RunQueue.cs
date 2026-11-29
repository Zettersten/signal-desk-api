using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SignalDesk.Api.AI;
using SignalDesk.Api.Configuration;
using SignalDesk.Api.Contracts;
using SignalDesk.Api.Data;

namespace SignalDesk.Api.Ingestion;

public sealed class RunQueue(IDbContextFactory<DeskDb> factory, IOptions<DeskOptions> options, TimeProvider clock)
{
    private readonly SemaphoreSlim gate = new(1);

    public async Task<CollectionRun> EnqueueAsync(string sourceId, CancellationToken ct)
    {
        if (!options.Value.EnableCollectors || !options.Value.EnableLiveAi || !string.Equals(options.Value.Mode, "live"))
            throw new ApiException(503, "Enable the approved live collection workflow before queueing work.");
        await gate.WaitAsync(ct);
        try
        {
            var runId = Guid.NewGuid();
            var run = await DatabaseTransaction.RunAsync(factory, "source-runs", async (db, token) =>
            {
                var committed = await db.Runs.FindAsync([runId], token);
                if (committed is not null) return committed;
                var source = await db.Sources.SingleOrDefaultAsync(x => x.Id == sourceId, ct);
                if (source?.Approved != true)
                    throw new ApiException(400, "Choose an approved source.");
                var active = await db.Runs.FirstOrDefaultAsync(x => x.SourceId == sourceId &&
                    (x.State == "queued" || x.State == "running" || x.State == "retry" || x.State == "deferred"), ct);
                if (active is not null)
                {
                    if (active.JobTrackingId is null)
                    {
                        var payload = Wire.Encode(new CollectSource(active.Id));
                        var persisted = await db.Jobs.FirstOrDefaultAsync(x => x.PayloadJson == payload, ct);
                        if (persisted is null)
                        {
                            persisted = new CollectSource(active.Id).CreateJob<JobRecord>(expireOn: DateTime.UtcNow.AddDays(7));
                            db.Jobs.Add(persisted);
                        }
                        active.JobTrackingId = persisted.TrackingID;
                        await db.SaveChangesAsync(ct);
                    }
                    return active;
                }
                var created = new CollectionRun { Id = runId, SourceId = sourceId, CreatedUtc = clock.GetUtcNow().UtcDateTime };
                source.NextDueUtc = clock.GetUtcNow().UtcDateTime.AddHours(string.Equals(source.Kind, "rss") ? 1 : 24);
                var job = new CollectSource(created.Id).CreateJob<JobRecord>(expireOn: DateTime.UtcNow.AddDays(7));
                created.JobTrackingId = job.TrackingID;
                db.Runs.Add(created);
                db.Jobs.Add(job);
                await db.SaveChangesAsync(ct);
                return created;
            }, ct);
            new CollectSource(run.Id).TriggerJobExecution();
            return run;
        }
        finally { gate.Release(); }
    }
}
