using Microsoft.EntityFrameworkCore;

namespace SignalDesk.Api.Data;

public class DeskDb(DbContextOptions options) : DbContext(options)
{
    public DbSet<DatasetRow> Dataset => Set<DatasetRow>();
    public DbSet<CompetitorRow> Competitors => Set<CompetitorRow>();
    public DbSet<PublisherRow> Publishers => Set<PublisherRow>();
    public DbSet<SourceRow> Sources => Set<SourceRow>();
    public DbSet<DocumentRow> Documents => Set<DocumentRow>();
    public DbSet<ArticleImageRow> ArticleImages => Set<ArticleImageRow>();
    public DbSet<SignalRow> Signals => Set<SignalRow>();
    public DbSet<ProfileFact> Facts => Set<ProfileFact>();
    public DbSet<ActivityRow> Activities => Set<ActivityRow>();
    public DbSet<AiExecution> AiExecutions => Set<AiExecution>();
    public DbSet<ReviewRow> Reviews => Set<ReviewRow>();
    public DbSet<SearchHitRow> SearchHits => Set<SearchHitRow>();
    public DbSet<CollectionRun> Runs => Set<CollectionRun>();
    public DbSet<JobRecord> Jobs => Set<JobRecord>();
    public DbSet<ProfileRevision> ProfileRevisions => Set<ProfileRevision>();
    public DbSet<SectorSignalRow> SectorSignals => Set<SectorSignalRow>();
    public DbSet<AnalysisRun> AnalysisRuns => Set<AnalysisRun>();
    public DbSet<SignalSummaryRow> SignalSummaries => Set<SignalSummaryRow>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<JobRecord>().HasKey(x => x.TrackingID);
        model.Entity<JobRecord>().HasIndex(x => new { x.QueueID, x.IsComplete, x.ExecuteAfter });
        model.Entity<SourceRow>().HasIndex(x => x.Url).IsUnique();
        model.Entity<DocumentRow>().HasIndex(x => new { x.CanonicalUrl, x.ContentHash }).IsUnique();
        model.Entity<SignalRow>().HasIndex(x => new { x.PublishedUtc, x.Id });
        model.Entity<SignalRow>().ToTable(t => t.HasCheckConstraint("CK_Importance", "\"Importance\" BETWEEN 0 AND 100"));
        model.Entity<AiExecution>().HasIndex(x => new { x.Provider, x.Operation, x.InputHash, x.CreatedUtc });
        model.Entity<ProfileFact>().HasIndex(x => new { x.CompetitorId, x.DocumentId, x.Kind, x.Label }).IsUnique();
        model.Entity<ReviewRow>().HasIndex(x => x.DocumentId).IsUnique();
        model.Entity<SectorSignalRow>().HasIndex(x => x.DocumentId).IsUnique();
        model.Entity<SectorSignalRow>().HasIndex(x => x.PublishedUtc);
        model.Entity<AnalysisRun>().HasIndex(x => new { x.State, x.NextAttemptUtc });
        model.Entity<SignalSummaryRow>().HasKey(x => x.SignalId);
        model.Entity<ArticleImageRow>().HasOne(x => x.Document).WithOne().HasForeignKey<ArticleImageRow>(x => x.DocumentId);
        foreach (var relation in model.Model.GetEntityTypes().SelectMany(x => x.GetForeignKeys()))
            relation.DeleteBehavior = DeleteBehavior.Restrict;
    }
}
