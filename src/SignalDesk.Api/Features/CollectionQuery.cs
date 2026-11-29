namespace SignalDesk.Api.Features;

public sealed class CollectionQuery
{
    public string? SourceId { get; set; }
    public string? State { get; set; }
    public int Limit { get; set; } = 50;
}
