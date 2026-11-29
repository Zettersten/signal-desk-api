namespace SignalDesk.Api.Monitoring;

public sealed record OperationsSnapshot(DateTime ObservedUtc, bool DatabaseAvailable, bool CollectionEnabled,
    int FailedRuns, int StaleJobs, int ProviderErrors, int UnresolvedExecutions,
    decimal ReservedUsd, decimal DailyBudgetUsd, int SearchQueries, int DailySearchQueries,
    int Documents, int DailyDocuments)
{
    public int SchemaVersion => 1;
    public decimal BudgetPercent => DailyBudgetUsd > 0 ? 100 * ReservedUsd / DailyBudgetUsd : 0;
    public decimal SearchPercent => DailySearchQueries > 0 ? 100m * SearchQueries / DailySearchQueries : 0;
    public decimal DocumentPercent => DailyDocuments > 0 ? 100m * Documents / DailyDocuments : 0;
    public decimal MaximumLimitPercent => Math.Max(BudgetPercent, Math.Max(SearchPercent, DocumentPercent));
}
