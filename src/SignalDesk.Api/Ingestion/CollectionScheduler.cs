using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SignalDesk.Api.AI;
using SignalDesk.Api.Configuration;
using SignalDesk.Api.Contracts;
using SignalDesk.Api.Data;

namespace SignalDesk.Api.Ingestion;

public sealed class CollectionScheduler(
    IDbContextFactory<DeskDb> factory, RunQueue queue, IOptions<DeskOptions> options, ILogger<CollectionScheduler> logger, TimeProvider clock)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.EnableCollectors) return;
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1), clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var db = await factory.CreateDbContextAsync(stoppingToken);
                var now = clock.GetUtcNow().UtcDateTime;
                var due = await db.Sources.Where(x => x.Approved && x.NextDueUtc <= now)
                    .OrderBy(x => x.NextDueUtc).Take(3).Select(x => x.Id).ToArrayAsync(stoppingToken);
                foreach (var id in due)
                {
                    try { await queue.EnqueueAsync(id, stoppingToken); }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { throw; }
                    catch (Exception error) { logger.LogWarning("Source {SourceId} scheduling failed with {ErrorType}", id, error.GetType().Name); }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception error) { logger.LogWarning("Collection scheduling deferred: {Type}", error.GetType().Name); }
        }
    }
}
