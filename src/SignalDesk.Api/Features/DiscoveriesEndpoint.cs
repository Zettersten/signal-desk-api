using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using SignalDesk.Api.Data;

namespace SignalDesk.Api.Features;

public sealed class DiscoveriesEndpoint(IDbContextFactory<DeskDb> factory) : Endpoint<CollectionQuery, DiscoveryInfo[]>
{
    public override void Configure()
    {
        Get("/v1/discoveries");
        AllowAnonymous();
        Description(x => x.WithTags("Ingestion"));
        Summary(x =>
        {
            x.Summary = "Browse source discoveries and article capture outcomes";
            x.Description = "Discovery excerpts are provider/source metadata, not verified published signals. Includes indexed-only, retry, quarantined and outside-lookback outcomes.";
        });
    }

    public override async Task HandleAsync(CollectionQuery req, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var query = db.SearchHits.AsNoTracking().AsQueryable();
        if (req.SourceId is not null) query = query.Where(x => x.SourceId == req.SourceId);
        if (req.State is not null) query = query.Where(x => x.State == req.State);
        await Send.OkAsync(await query.OrderByDescending(x => x.DiscoveredUtc).Take(req.Limit)
            .Select(x => new DiscoveryInfo(x.Id, x.SourceId, x.Source.Publisher.Name, x.Title, x.Url, x.Snippet,
                x.Date, x.DiscoveredUtc, x.State, x.Attempts, x.NextAttemptUtc, x.Error)).ToArrayAsync(ct), ct);
    }
}
