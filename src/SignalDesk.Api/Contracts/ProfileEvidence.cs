namespace SignalDesk.Api.Contracts;

public sealed record ProfileEvidence(string Id, string Url, string Title, DateTime RetrievedUtc,
    string Kind, string Access, string? ContentSha256, string[] Excerpts);
