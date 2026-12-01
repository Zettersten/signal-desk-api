namespace SignalDesk.Api.Data;

public sealed class SignalSummaryRow
{
    public string SignalId { get; set; } = "";
    public string Summary { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
}
