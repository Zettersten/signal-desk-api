namespace SignalDesk.Api.Features;

public sealed record DiscoveryInfo(string Id, string SourceId, string Publisher, string Title, string Url,
    string Excerpt, string? ReportedDate, DateTime DiscoveredUtc, string State, int Attempts, DateTime? NextAttemptUtc, string? Error);
