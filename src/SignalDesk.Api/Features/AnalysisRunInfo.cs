namespace SignalDesk.Api.Features;

public sealed record AnalysisRunInfo(string Id, string State, string Trigger, int Attempts, DateTime CreatedUtc,
    DateTime NextAttemptUtc, DateTime? LeaseUntilUtc, DateTime? FinishedUtc, string InputHash, string? Error);
