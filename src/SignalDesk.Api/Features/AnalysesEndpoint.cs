using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using SignalDesk.Api.Contracts;
using SignalDesk.Api.Data;

namespace SignalDesk.Api.Features;

public sealed class AnalysesEndpoint(IDbContextFactory<DeskDb> factory) : Endpoint<IntelligenceQuery, ScheduledAnalysis[]>
{
    public override void Configure()
    {
        Get("/v1/intelligence/analyses");
        AllowAnonymous();
        Description(x => x.WithTags("Intelligence"));
        Summary(x => x.Summary = "Read automatically scheduled, cited mission analyses and their immutable evidence snapshots");
    }

    public override async Task HandleAsync(IntelligenceQuery req, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var query = db.AnalysisRuns.AsNoTracking().Where(x => x.State == "published" && x.ResultJson != null);
        if (req.After is { } after) { var utc = after.ToUniversalTime(); query = query.Where(x => x.FinishedUtc >= utc); }
        var rows = await query.OrderByDescending(x => x.FinishedUtc).Take(req.Limit).Select(x => x.ResultJson!).ToArrayAsync(ct);
        await Send.OkAsync(rows.Select(Wire.Decode<ScheduledAnalysis>).ToArray(), ct);
    }
}
