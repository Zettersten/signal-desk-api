namespace SignalDesk.Api.AI;

public sealed class RejectedProviderResponse(string code, string? requestId, string responseHash,
    long? inputTokens = null, long? outputTokens = null) : Exception("Provider response received but rejected: " + code)
{
    public string Code { get; } = code;
    public string? RequestId { get; } = requestId;
    public string ResponseHash { get; } = responseHash;
    public long? InputTokens { get; } = inputTokens;
    public long? OutputTokens { get; } = outputTokens;
}
