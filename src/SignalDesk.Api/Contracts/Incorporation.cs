namespace SignalDesk.Api.Contracts;

public sealed record Incorporation(string Date, string? Detail = null, string? Source = null);
