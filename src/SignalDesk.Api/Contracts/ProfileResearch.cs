namespace SignalDesk.Api.Contracts;

public sealed record ProfileResearch(string BatchId, DateTime AsOfUtc, string Status, string OperatingStatus,
    string Relationship, string AnalystAssessment, string[] Limitations, ProfileEvidence[] Sources,
    string? LogoSourceUrl, string? IconSourceUrl, string BrandAssetStatus);
