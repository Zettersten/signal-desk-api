using System.Data;
using Microsoft.EntityFrameworkCore;

namespace SignalDesk.Api.Data;

public static class DatabaseTransaction
{
    public static async Task<T> RunAsync<T>(IDbContextFactory<DeskDb> factory, string? lockName,
        Func<DeskDb, CancellationToken, Task<T>> action, CancellationToken ct, IsolationLevel isolation = IsolationLevel.ReadCommitted)
    {
        await using var strategyContext = await factory.CreateDbContextAsync(ct);
        return await strategyContext.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            await using var transaction = await db.Database.BeginTransactionAsync(db.Database.IsSqlite() ? IsolationLevel.Serializable : isolation, ct);
            if (db.Database.IsNpgsql() && lockName is not null)
                await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockName}, 0))", ct);
            var result = await action(db, ct);
            await transaction.CommitAsync(ct);
            return result;
        });
    }
}
