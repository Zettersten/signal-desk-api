namespace SignalDesk.Api.Data;

public sealed class SectorSignalRow
{
    public string Id { get; set; } = "";
    public string DocumentId { get; set; } = "";
    public DocumentRow Document { get; set; } = null!;
    public DateTime PublishedUtc { get; set; }
    public DateTime CreatedUtc { get; set; }
    public string Category { get; set; } = "";
    public string PayloadJson { get; set; } = "";
}
