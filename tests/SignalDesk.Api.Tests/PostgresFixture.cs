using Microsoft.EntityFrameworkCore;
using Npgsql;
using SignalDesk.Api.Data;

namespace SignalDesk.Api.Tests;

public sealed class PostgresFixture : IDbContextFactory<DeskDb>, IAsyncDisposable
{
    private readonly string admin = Environment.GetEnvironmentVariable("SIGNAL_DESK_TEST_POSTGRES")!;
    private readonly string name = $"signal_desk_test_{Guid.NewGuid():N}";
    private NpgsqlDataSource source = null!;
    public string ConnectionString { get; private set; } = "";

    public async Task InitializeAsync(string mode, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(admin);
        await connection.OpenAsync(ct);
        await using var create = connection.CreateCommand();
        create.CommandText = $"CREATE DATABASE \"{name}\"";
        await create.ExecuteNonQueryAsync(ct);
        ConnectionString = new NpgsqlConnectionStringBuilder(admin) { Database = name }.ConnectionString;
        source = NpgsqlDataSource.Create(ConnectionString);
        await using var db = CreateDbContext();
        await SeedData.InitializeAsync(db, mode, ct);
    }

    public DeskDb CreateDbContext() => new PostgresDeskDb(new DbContextOptionsBuilder<PostgresDeskDb>()
        .UseNpgsql(source, options => options.EnableRetryOnFailure(3)).Options);

    public async ValueTask DisposeAsync()
    {
        if (source is not null) await source.DisposeAsync();
        await using var connection = new NpgsqlConnection(admin);
        await connection.OpenAsync();
        await using var drop = connection.CreateCommand();
        drop.CommandText = $"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)";
        await drop.ExecuteNonQueryAsync();
    }
}
