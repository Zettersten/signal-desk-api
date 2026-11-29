namespace SignalDesk.Api.Contracts;

public sealed record ScheduledAnalysis(string Id, DateTime CreatedUtc, DateTime WindowStartUtc, DateTime WindowEndUtc,
    string Title, string Text, Signal[] Evidence, string Trigger = "scheduled");
