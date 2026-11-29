using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SignalDesk.Api.Configuration;

namespace SignalDesk.Api.Data;

public sealed class DatabaseReadiness(IDbContextFactory<DeskDb> factory, DatabaseConfiguration configuration,
    IOptions<DeskOptions> options, ILogger<DatabaseReadiness> logger)
{
    public async Task<bool> CheckAsync(CancellationToken ct)
    {
        if (!configuration.Configured) return false;
        try
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            if (!await db.Database.CanConnectAsync(ct) || (await db.Database.GetPendingMigrationsAsync(ct)).Any()) return false;
            return await db.Dataset.AsNoTracking().AnyAsync(x => x.Id == 1 && x.Mode == options.Value.Mode, ct);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogWarning("Database readiness failed with {ErrorType}", error.GetType().Name);
            return false;
        }
    }
}
