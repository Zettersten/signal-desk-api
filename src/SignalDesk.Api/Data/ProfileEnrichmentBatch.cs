using SignalDesk.Api.Contracts;

namespace SignalDesk.Api.Data;

public sealed record ProfileEnrichmentBatch(string Id, DateTime AsOfUtc, Competitor[] Competitors, Publisher[] Publishers);
