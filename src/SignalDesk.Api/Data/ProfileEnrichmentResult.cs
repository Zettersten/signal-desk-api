namespace SignalDesk.Api.Data;

public sealed record ProfileEnrichmentResult(string BatchId, bool Applied, int Competitors, int Publishers, int AlreadyApplied);
