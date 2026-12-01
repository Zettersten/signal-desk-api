using Microsoft.EntityFrameworkCore;
using SignalDesk.Api.Contracts;

namespace SignalDesk.Api.Data;

public static class SeedData
{
    public static async Task InitializeAsync(DeskDb db, CancellationToken ct = default)
    {
        await db.Database.MigrateAsync(ct);
        if (db.Database.IsSqlite()) await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", ct);
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            if (db.Database.IsNpgsql())
                await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(73184001)", ct);
            await ImportAsync(db, ct);
            await transaction.CommitAsync(ct);
        });
    }

    private static async Task ImportAsync(DeskDb db, CancellationToken ct)
    {
        var dataset = await db.Dataset.FindAsync([1], ct);
        if (dataset is not null && !string.Equals(dataset.Mode, "live", StringComparison.Ordinal))
            throw new InvalidOperationException("Database is not a live dataset. Choose a separate database.");
        if (dataset is null) db.Dataset.Add(new() { Mode = "live" });
        if (!await db.Publishers.AnyAsync(ct)) await SeedPublishersAsync(db, ct);
        await MarketCompanyRegistry.ImportAsync(db, ct);
        await PublisherRegistry.ImportAsync(db, ct);
        await db.SaveChangesAsync(ct);
    }

    private static async Task SeedPublishersAsync(DeskDb db, CancellationToken ct)
    {
        var registry = Wire.Decode<SourceSeed[]>(await File.ReadAllTextAsync(
            Path.Combine(AppContext.BaseDirectory, "data/sources.json"), ct));
        foreach (var seed in registry) AddLivePublisher(db, seed);
    }

    private static void AddLivePublisher(DeskDb db, SourceSeed seed)
    {
        var id = CatalogStore.Slug(seed.Publisher);
        db.Publishers.Add(new()
        {
            Id = id,
            Name = seed.Publisher,
            Website = seed.Website,
            TopicsJson = Wire.Encode(seed.Categories),
            ProfileJson = Wire.Encode(new Publisher(id, seed.Publisher,
                string.Concat(seed.Publisher.Split(' ').Select(w => w[0])).ToUpperInvariant()[..Math.Min(3, seed.Publisher.Split(' ').Length)],
                "blue", seed.Website))
        });
        db.Sources.Add(new()
        {
            Id = id,
            PublisherId = id,
            Url = seed.Website,
            NextDueUtc = DateTime.UtcNow,
            Status = "pending-approval"
        });
    }
}
