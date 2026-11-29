using Microsoft.EntityFrameworkCore;
using SignalDesk.Api.Configuration;

namespace SignalDesk.Api.Data;

public static class DatabaseInitialization
{
    public static async Task InitializeAsync(IServiceProvider services, IConfiguration configuration, DeskOptions desk,
        DatabaseConfiguration database, bool local, CancellationToken ct)
    {
        var migrationConnection = configuration["SIGNAL_DESK_MIGRATION_CONNECTION"];
        if (!database.LocalSqlite && !string.IsNullOrWhiteSpace(migrationConnection))
        {
            await using var source = PostgresConnection.CreateDataSource(migrationConnection, desk, local);
            await using var db = new PostgresDeskDb(new DbContextOptionsBuilder<PostgresDeskDb>()
                .UseNpgsql(source, pg => pg.EnableRetryOnFailure(3)).Options);
            await SeedData.InitializeAsync(db, desk.Mode, ct);
            return;
        }
        await using var context = await services.GetRequiredService<IDbContextFactory<DeskDb>>().CreateDbContextAsync(ct);
        await SeedData.InitializeAsync(context, desk.Mode, ct);
    }
}
