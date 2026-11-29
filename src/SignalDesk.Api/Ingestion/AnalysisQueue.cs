using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SignalDesk.Api.Contracts;
using SignalDesk.Api.Data;

namespace SignalDesk.Api.Ingestion;

public sealed class AnalysisQueue(IDbContextFactory<DeskDb> factory, TimeProvider clock)
{
    public async Task<string> EnqueueDueAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var slot = new DateTime(now.Year, now.Month, now.Day, now.Hour / 6 * 6, 0, 0, DateTimeKind.Utc);
        var id = "mission-v2-" + slot.ToString("yyyyMMddHH", CultureInfo.InvariantCulture);
        return await DatabaseTransaction.RunAsync(factory, "analysis-queue", async (db, token) =>
        {
            if (await db.AnalysisRuns.AnyAsync(x => x.Id == id, token)) return id;
            var from = now.AddDays(-30);
            var company = await db.Signals.AsNoTracking().Where(x => x.PublishedUtc >= from && x.PublishedUtc <= now)
                .OrderByDescending(x => x.PublishedUtc).Take(30).Select(x => x.PayloadJson).ToArrayAsync(token);
            var sector = await db.SectorSignals.AsNoTracking().Where(x => x.PublishedUtc >= from && x.PublishedUtc <= now)
                .OrderByDescending(x => x.PublishedUtc).Take(30).Select(x => x.PayloadJson).ToArrayAsync(token);
            var records = SelectEvidence(company.Concat(sector).Select(Wire.Decode<Signal>).ToArray());
            var hash = CatalogStore.Hash("mission-v2:" + Wire.Encode(records));
            var unchanged = await db.AnalysisRuns.AnyAsync(x => x.InputHash == hash && x.State == "published", token);
            var input = new BriefInput(records,
                "Write a concise HawkEye 360 mission watch: one short factual sentence per selected record, at most 8 facts, each with its exact [record-id]. " +
                "Cover competitor moves and sector developments in RF intelligence, GNSS interference, space domain awareness, defence procurement and satellite technology. " +
                "Then add separately labelled Interpretation:, Evidence gap:, and Next verification: paragraphs. Preserve announced, planned and beta qualifiers. " +
                "Interpretations are hypotheses, not additional factual claims. Use only the supplied evidence.", "Strategy leadership");
            db.AnalysisRuns.Add(new()
            {
                Id = id,
                CreatedUtc = now,
                WindowStartUtc = from,
                WindowEndUtc = now,
                NextAttemptUtc = now,
                InputJson = Wire.Encode(input),
                InputHash = hash,
                State = records.Length == 0 || unchanged ? "skipped" : "queued",
                Error = records.Length == 0 ? "No evidence in the 30-day window." : unchanged ? "Evidence unchanged since the last published analysis." : null,
                FinishedUtc = records.Length == 0 || unchanged ? now : null
            });
            await db.SaveChangesAsync(token);
            return id;
        }, ct);
    }

    private static Signal[] SelectEvidence(Signal[] records)
    {
        // Include both scopes and avoid a single company consuming the full context.
        var selected = records.GroupBy(x => x.Scope, StringComparer.Ordinal).SelectMany(g => g
            .OrderByDescending(x => x.PublishedAt, StringComparer.Ordinal)
            .GroupBy(x => string.Equals(x.Scope, "sector", StringComparison.Ordinal) ? x.Category : x.CompetitorId, StringComparer.Ordinal)
            .SelectMany(c => c.Take(2)).OrderByDescending(x => x.PublishedAt, StringComparer.Ordinal).Take(4)).Take(8).ToArray();
        var size = 0;
        return selected.Select(x => x with { Paragraphs = [] }).Where(x => (size += Wire.Encode(x).Length) <= 45000)
            .OrderBy(x => x.Id, StringComparer.Ordinal).ToArray();
    }

    public Task<AnalysisRun?> ClaimAsync(CancellationToken ct) => DatabaseTransaction.RunAsync(factory, "analysis-queue", async (db, token) =>
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var run = await db.AnalysisRuns.Where(x => (x.State == "queued" || x.State == "retry" || x.State == "deferred" || x.State == "running") &&
            x.NextAttemptUtc <= now && (x.LeaseUntilUtc == null || x.LeaseUntilUtc <= now))
            .OrderBy(x => x.CreatedUtc).FirstOrDefaultAsync(token);
        if (run is null) return null;
        run.State = "running";
        run.Attempts++;
        run.LeaseUntilUtc = now.AddMinutes(5);
        await db.SaveChangesAsync(token);
        return run;
    }, ct);
}
