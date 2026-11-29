namespace SignalDesk.Api.Ingestion;

public interface ISourceFetcher
{
    Task<FetchedPage> FetchAsync(string address, string approvedUrl, CancellationToken ct);
}
