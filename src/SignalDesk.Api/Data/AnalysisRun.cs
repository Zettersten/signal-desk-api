namespace SignalDesk.Api.Data;

public sealed class AnalysisRun
{
    public string Id { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
    public DateTime WindowStartUtc { get; set; }
    public DateTime WindowEndUtc { get; set; }
    public string State { get; set; } = "queued";
    public string Trigger { get; set; } = "scheduled";
    public DateTime NextAttemptUtc { get; set; }
    public DateTime? LeaseUntilUtc { get; set; }
    public DateTime? FinishedUtc { get; set; }
    public int Attempts { get; set; }
    public string InputHash { get; set; } = "";
    public string InputJson { get; set; } = "";
    public string? DraftJson { get; set; }
    public string? ResultJson { get; set; }
    public string? Error { get; set; }
}
