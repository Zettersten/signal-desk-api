using System.Globalization;
using FastEndpoints;
using SignalDesk.Api.Configuration;
using SignalDesk.Api.Contracts;
using SignalDesk.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace SignalDesk.Api.Features;

public sealed class SignalEndpoint(IDbContextFactory<DeskDb> factory) : Endpoint<IdRequest, Signal>
{
    public override void Configure()
    {
        Get("/v1/signals/{id}");
        AllowAnonymous();
        Description(b => b.WithTags("Catalog").Produces<Signal>(200).ProducesProblem(404));
        Summary(s =>
        {
            s.Summary = "Get one signal";
            s.Description = "Returns a single signal by `id`, including its source paragraphs. Use the paragraph IDs to check where each statement came from.";
        });
    }
    public override async Task HandleAsync(IdRequest req, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var json = await db.Signals.AsNoTracking().Where(x => x.Id == req.Id).Select(x => x.PayloadJson).FirstOrDefaultAsync(ct)
            ?? await db.SectorSignals.AsNoTracking().Where(x => x.Id == req.Id).Select(x => x.PayloadJson).FirstOrDefaultAsync(ct);
        if (json is null) { await Send.NotFoundAsync(ct); return; }
        await Send.OkAsync(Wire.Decode<Signal>(json), ct);
    }
}
