using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using SignalDesk.Api.Data;

namespace SignalDesk.Api.Features;

public sealed class RunsEndpoint(IDbContextFactory<DeskDb> factory) : Endpoint<CollectionQuery, CollectionRun[]>
{
    public override void Configure()
    {
        Get("/v1/ingestion/runs");
        AllowAnonymous();
        Description(x => x.WithTags("Ingestion"));
        Summary(x => x.Summary = "Inspect recent collection runs, partial failures, and progress across sources");
    }

    public override async Task HandleAsync(CollectionQuery req, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var query = db.Runs.AsNoTracking().AsQueryable();
        if (req.SourceId is not null) query = query.Where(x => x.SourceId == req.SourceId);
        if (req.State is not null) query = query.Where(x => x.State == req.State);
        await Send.OkAsync(await query.OrderByDescending(x => x.CreatedUtc).Take(req.Limit).ToArrayAsync(ct), ct);
    }
}
