namespace SignalDesk.Api.Ingestion;

public interface IArticleImageFetcher
{
    Task<FetchedAsset> FetchImageAsync(string address, string publisher, CancellationToken ct);
}
