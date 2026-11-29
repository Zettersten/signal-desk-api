namespace SignalDesk.Api.Features;

public sealed class IntelligenceQuery
{
    public int Limit { get; set; } = 20;
    public string? Category { get; set; }
    public DateTime? After { get; set; }
}
