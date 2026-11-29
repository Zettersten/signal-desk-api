namespace SignalDesk.Api.Features;

public sealed record CoverageInfo(DateTime ObservedUtc, int ApprovedSources, int DueSources, int SourcesWithFailures,
    int PublishedSignals, int PendingReview, int Discoveries, DateTime? LatestPublicationUtc, DateTime? LatestCollectionUtc,
    IReadOnlyDictionary<string, int> Categories, IReadOnlyDictionary<string, int> Competitors,
    int SectorSignals = 0, int PublishedAnalyses = 0, DateTime? LatestAnalysisUtc = null);
