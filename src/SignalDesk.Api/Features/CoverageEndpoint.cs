using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using SignalDesk.Api.Data;

namespace SignalDesk.Api.Features;

public sealed class CoverageEndpoint(IDbContextFactory<DeskDb> factory, TimeProvider clock) : EndpointWithoutRequest<CoverageInfo>
{
    public override void Configure()
    {
        Get("/v1/intelligence/coverage");
        AllowAnonymous();
        Description(x => x.WithTags("Intelligence"));
        Summary(x => x.Summary = "Measure collection freshness and published competitor/topic coverage");
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var categories = await db.Signals.GroupBy(x => x.Category).Select(x => new { Name = x.Key, Count = x.Count() }).ToArrayAsync(ct);
        var competitors = await db.Signals.GroupBy(x => x.CompetitorId).Select(x => new { Name = x.Key, Count = x.Count() }).ToArrayAsync(ct);
        await Send.OkAsync(new(now, await db.Sources.CountAsync(x => x.Approved, ct),
            await db.Sources.CountAsync(x => x.Approved && x.NextDueUtc <= now, ct),
            await db.Sources.CountAsync(x => x.Approved && (x.ConsecutiveFailures > 0 || x.Status == "partial"), ct),
            await db.Signals.CountAsync(ct), await db.Reviews.CountAsync(x => x.State == "pending", ct),
            await db.SearchHits.CountAsync(ct), await db.Signals.MaxAsync(x => (DateTime?)x.PublishedUtc, ct),
            await db.Sources.MaxAsync(x => x.LastSuccessUtc, ct),
            categories.ToDictionary(x => x.Name, x => x.Count, StringComparer.Ordinal),
            competitors.ToDictionary(x => x.Name, x => x.Count, StringComparer.Ordinal),
            await db.SectorSignals.CountAsync(ct), await db.AnalysisRuns.CountAsync(x => x.State == "published", ct),
            await db.AnalysisRuns.Where(x => x.State == "published").MaxAsync(x => x.FinishedUtc, ct)), ct);
    }
}
