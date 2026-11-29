using Microsoft.EntityFrameworkCore;
using SignalDesk.Api.AI;
using SignalDesk.Api.Configuration;
using SignalDesk.Api.Contracts;
using SignalDesk.Api.Data;

namespace SignalDesk.Api.Ingestion;

public sealed class AnalysisProcessor(IDbContextFactory<DeskDb> factory, IIntelligenceModel model,
    IDecisionService decisions, TimeProvider clock)
{
    public async Task ProcessAsync(AnalysisRun claimed, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromMinutes(2));
        try
        {
            await using var db = await factory.CreateDbContextAsync(deadline.Token);
            var run = await db.AnalysisRuns.SingleAsync(x => x.Id == claimed.Id, deadline.Token);
            if (run.Attempts != claimed.Attempts || !string.Equals(run.State, "running", StringComparison.Ordinal)) return;
            var input = Wire.Decode<BriefInput>(run.InputJson);
            var draft = run.DraftJson is null ? await model.ScheduledBriefAsync(input, deadline.Token) : Wire.Decode<BriefDraft>(run.DraftJson);
            run.DraftJson = Wire.Encode(draft);
            await db.SaveChangesAsync(deadline.Token);
            var checkedDraft = draft with { Text = string.Join("\n\n", draft.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries)) };
            if (!AnalysisCitations.Valid(checkedDraft, input.Records) || !await decisions.SupportsAsync(input.Records, checkedDraft, deadline.Token))
            {
                run.State = "needs-review";
                run.Error = "Scheduled analysis failed citation or evidence support validation.";
            }
            else
            {
                run.ResultJson = Wire.Encode(new ScheduledAnalysis(run.Id, clock.GetUtcNow().UtcDateTime, run.WindowStartUtc,
                    run.WindowEndUtc, "HawkEye 360 scheduled mission watch", checkedDraft.Text, input.Records));
                run.State = "published";
                run.Error = null;
            }
            run.LeaseUntilUtc = null;
            run.FinishedUtc = clock.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(deadline.Token);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            var run = await db.AnalysisRuns.SingleAsync(x => x.Id == claimed.Id, ct);
            if (run.Attempts != claimed.Attempts || !string.Equals(run.State, "running", StringComparison.Ordinal)) return;
            var now = clock.GetUtcNow().UtcDateTime;
            run.State = error is ApiException { Status: 429 } ? "deferred" : error is ApiException { Status: 409 } ? "needs-review" :
                run.Attempts >= 3 ? "failed" : "retry";
            run.NextAttemptUtc = string.Equals(run.State, "deferred", StringComparison.Ordinal) ? now.Date.AddDays(1).AddMinutes(1) : now.AddMinutes(Math.Pow(2, run.Attempts));
            run.LeaseUntilUtc = null;
            run.Error = error is ApiException api ? $"HTTP {api.Status}: {api.Message}" : error.GetType().Name;
            if (run.State is "failed" or "needs-review") run.FinishedUtc = now;
            await db.SaveChangesAsync(ct);
        }
    }
}
