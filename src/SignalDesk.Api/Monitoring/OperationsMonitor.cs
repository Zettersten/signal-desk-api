using SignalDesk.Api.Contracts;

namespace SignalDesk.Api.Monitoring;

public sealed class OperationsMonitor(OperationsSnapshotReader reader, TimeProvider clock, ILogger<OperationsMonitor> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1), clock);
        do
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(50));
                var snapshot = await reader.ReadAsync(timeout.Token);
                logger.LogInformation("SignalDeskOperations {SnapshotJson}", Wire.Encode(snapshot));
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception error)
            {
                logger.LogWarning("SignalDeskOperations {SnapshotJson}; read failed with {ErrorType}",
                    Wire.Encode(reader.Unavailable()), error.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
