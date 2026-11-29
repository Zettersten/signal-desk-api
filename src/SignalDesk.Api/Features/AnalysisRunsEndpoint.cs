using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using SignalDesk.Api.Data;

namespace SignalDesk.Api.Features;

public sealed class AnalysisRunsEndpoint(IDbContextFactory<DeskDb> factory) : Endpoint<IntelligenceQuery, AnalysisRunInfo[]>
{
    public override void Configure()
    {
        Get("/v1/intelligence/analysis-runs");
        AllowAnonymous();
        Description(x => x.WithTags("Intelligence"));
        Summary(x => x.Summary = "Inspect durable scheduled-analysis progress, retries, budget deferrals and review outcomes");
    }

    public override async Task HandleAsync(IntelligenceQuery req, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await Send.OkAsync(await db.AnalysisRuns.AsNoTracking().OrderByDescending(x => x.CreatedUtc).Take(req.Limit)
            .Select(x => new AnalysisRunInfo(x.Id, x.State, x.Trigger, x.Attempts, x.CreatedUtc, x.NextAttemptUtc,
                x.LeaseUntilUtc, x.FinishedUtc, x.InputHash, x.Error)).ToArrayAsync(ct), ct);
    }
}
