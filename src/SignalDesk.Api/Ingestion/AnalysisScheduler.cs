using Microsoft.Extensions.Options;
using SignalDesk.Api.Configuration;

namespace SignalDesk.Api.Ingestion;

public sealed class AnalysisScheduler(AnalysisQueue queue, AnalysisProcessor processor, SectorReviewRecovery recovery,
    IOptions<DeskOptions> options, ILogger<AnalysisScheduler> logger, TimeProvider clock) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.EnableCollectors || !options.Value.EnableLiveAi || !string.Equals(options.Value.Mode, "live", StringComparison.Ordinal)) return;
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1), clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                try { await recovery.RecheckAsync(stoppingToken); }
                catch (Exception error) when (error is not OperationCanceledException)
                { logger.LogWarning("Sector recheck deferred: {Type}", error.GetType().Name); }
                await queue.EnqueueDueAsync(stoppingToken);
                var run = await queue.ClaimAsync(stoppingToken);
                if (run is not null) await processor.ProcessAsync(run, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception error) { logger.LogWarning("Scheduled analysis deferred: {Type}", error.GetType().Name); }
        }
    }
}
