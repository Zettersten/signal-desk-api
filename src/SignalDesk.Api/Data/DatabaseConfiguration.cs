using Microsoft.EntityFrameworkCore;
using Npgsql;
using SignalDesk.Api.Configuration;

namespace SignalDesk.Api.Data;

public sealed record DatabaseConfiguration(bool Configured, bool LocalSqlite, string? DatabasePath)
{
    public static DatabaseConfiguration Register(WebApplicationBuilder builder, DeskOptions options)
    {
        var local = builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing");
        var connection = builder.Configuration["SIGNAL_DESK_CONNECTION"];
        var provider = string.Equals(options.DatabaseProvider, "Auto", StringComparison.OrdinalIgnoreCase)
            ? string.IsNullOrWhiteSpace(connection) ? local ? "Sqlite" : "Unconfigured" : "Postgres"
            : options.DatabaseProvider;
        if (string.Equals(provider, "Postgres", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(connection)) throw new InvalidOperationException("SIGNAL_DESK_CONNECTION is required for PostgreSQL.");
            builder.Services.AddSingleton(_ => PostgresConnection.CreateDataSource(connection, options, local));
            builder.Services.AddPooledDbContextFactory<PostgresDeskDb>((services, o) => o.UseNpgsql(
                services.GetRequiredService<NpgsqlDataSource>(), pg => pg.EnableRetryOnFailure(3)));
            builder.Services.AddSingleton<IDbContextFactory<DeskDb>, PostgresDeskFactory>();
            return new(true, false, null);
        }
        if (local && string.Equals(provider, "Sqlite", StringComparison.OrdinalIgnoreCase))
        {
            var path = Path.GetFullPath(options.DatabasePath.Replace("{mode}", options.Mode), builder.Environment.ContentRootPath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            builder.Services.AddPooledDbContextFactory<DeskDb>(o => o.UseSqlite($"Data Source={path};Foreign Keys=True;Default Timeout=10"));
            return new(true, true, path);
        }
        if (!string.Equals(provider, "Unconfigured", StringComparison.Ordinal))
            throw new InvalidOperationException("Select Postgres for hosted persistence, or Sqlite for local development.");
        builder.Services.AddSingleton<IDbContextFactory<DeskDb>, UnavailableDeskFactory>();
        return new(false, false, null);
    }
}
