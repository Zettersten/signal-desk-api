using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using SignalDesk.Api.Contracts;
using SignalDesk.Api.Data;

namespace SignalDesk.Api.Features;

public sealed class SectorSignalsEndpoint(IDbContextFactory<DeskDb> factory) : Endpoint<IntelligenceQuery, Signal[]>
{
    public override void Configure()
    {
        Get("/v1/intelligence/sectors");
        AllowAnonymous();
        Description(x => x.WithTags("Intelligence"));
        Summary(x =>
        {
            x.Summary = "Read supported sector-wide intelligence";
            x.Description = "Newest-first government and industry signals with scope=sector and an empty competitorId. These are not competitor profiles. Filter by category or after, and limit to 1–100 records.";
        });
    }

    public override async Task HandleAsync(IntelligenceQuery req, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var query = db.SectorSignals.AsNoTracking().AsQueryable();
        if (req.Category is not null) query = query.Where(x => x.Category == req.Category);
        if (req.After is { } after) { var utc = after.ToUniversalTime(); query = query.Where(x => x.PublishedUtc >= utc); }
        var rows = await query.OrderByDescending(x => x.PublishedUtc).ThenBy(x => x.Id).Take(req.Limit).Select(x => x.PayloadJson).ToArrayAsync(ct);
        await Send.OkAsync(rows.Select(Wire.Decode<Signal>).ToArray(), ct);
    }
}
