using Microsoft.EntityFrameworkCore;

namespace SignalDesk.Api.Data;

public sealed class PostgresDeskDb(DbContextOptions<PostgresDeskDb> options) : DeskDb(options)
{
    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);
        model.Entity<AiExecution>().Property(x => x.ReservedUsd).HasPrecision(18, 6);
        RemoveIndex<DocumentRow>(model, nameof(DocumentRow.CanonicalUrl), nameof(DocumentRow.ContentHash));
        RemoveIndex<SourceRow>(model, nameof(SourceRow.Url));
        RemoveIndex<ProfileFact>(model, nameof(ProfileFact.CompetitorId), nameof(ProfileFact.DocumentId), nameof(ProfileFact.Kind), nameof(ProfileFact.Label));
        model.Entity<DocumentRow>().Property<string>("CanonicalUrlHash").HasComputedColumnSql("md5(\"CanonicalUrl\")", stored: true);
        model.Entity<DocumentRow>().HasIndex("CanonicalUrlHash", nameof(DocumentRow.ContentHash)).IsUnique();
        model.Entity<SourceRow>().Property<string>("UrlHash").HasComputedColumnSql("md5(\"Url\")", stored: true);
        model.Entity<SourceRow>().HasIndex("UrlHash").IsUnique();
        model.Entity<ProfileFact>().Property<string>("LabelHash").HasComputedColumnSql("md5(\"Label\")", stored: true);
        model.Entity<ProfileFact>().HasIndex(nameof(ProfileFact.CompetitorId), nameof(ProfileFact.DocumentId), nameof(ProfileFact.Kind), "LabelHash").IsUnique();
        model.Entity<SignalRow>().HasIndex(x => x.DocumentId).IsUnique();
        model.Entity<CollectionRun>().HasIndex(x => x.SourceId).IsUnique()
            .HasFilter("\"State\" IN ('queued', 'running', 'retry', 'deferred')");
    }

    private static void RemoveIndex<T>(ModelBuilder model, params string[] names) where T : class
    {
        var entity = model.Entity<T>().Metadata;
        var index = entity.GetIndexes().Single(x => x.Properties.Select(p => p.Name).SequenceEqual(names, StringComparer.Ordinal));
        entity.RemoveIndex(index);
    }
}
