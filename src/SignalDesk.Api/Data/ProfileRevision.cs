namespace SignalDesk.Api.Data;

public sealed class ProfileRevision
{
    public string Id { get; set; } = "";
    public string BatchId { get; set; } = "";
    public string Entity { get; set; } = "";
    public string EntityId { get; set; } = "";
    public DateTime AppliedUtc { get; set; }
    public string BeforeJson { get; set; } = "";
    public string AfterJson { get; set; } = "";
    public string ManifestSha256 { get; set; } = "";
}
