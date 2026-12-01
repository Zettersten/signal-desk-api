namespace SignalDesk.Api.Ingestion;

public sealed record FetchedAsset(byte[] Bytes, string MediaType, Uri FinalUri);
