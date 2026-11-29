using Microsoft.EntityFrameworkCore;
using SignalDesk.Api.Data;

namespace SignalDesk.Api.Ingestion;

public sealed class SectorReviewRecovery(IDbContextFactory<DeskDb> factory, IntelligenceOrchestrator orchestrator, TimeProvider clock)
{
    public async Task RecheckAsync(CancellationToken ct)
    {
        for (var i = 0; i < 4; i++)
        {
            var document = await DatabaseTransaction.RunAsync(factory, "sector-recovery", async (db, token) =>
            {
                var cutoff = clock.GetUtcNow().UtcDateTime.AddDays(-30);
                var expired = clock.GetUtcNow().UtcDateTime.AddMinutes(-10);
                var review = await db.Reviews.Include(x => x.Document).Where(x => x.State == "pending" && !x.SectorRecheckComplete &&
                    (x.SectorRecheckedUtc == null || x.SectorRecheckedUtc <= expired) &&
                    x.Reason.StartsWith("Ambiguous relevance") && x.Document.PublishedUtc >= cutoff)
                    .OrderByDescending(x => x.Document.PublishedUtc).FirstOrDefaultAsync(token);
                if (review is null) return null;
                review.SectorRecheckedUtc = clock.GetUtcNow().UtcDateTime;
                await db.SaveChangesAsync(token);
                return review.Document;
            }, ct);
            if (document is null) return;
            try
            {
                await orchestrator.ProcessAsync(document, ct);
                await using var db = await factory.CreateDbContextAsync(ct);
                await db.Reviews.Where(x => x.DocumentId == document.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.SectorRecheckComplete, true), ct);
            }
            catch (SignalDesk.Api.Configuration.ApiException error) when (error.Status == 429)
            {
                await using var db = await factory.CreateDbContextAsync(CancellationToken.None);
                var tomorrow = clock.GetUtcNow().UtcDateTime.Date.AddDays(1);
                await db.Reviews.Where(x => x.DocumentId == document.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.SectorRecheckedUtc, tomorrow), CancellationToken.None);
                throw;
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                await using var db = await factory.CreateDbContextAsync(ct);
                await db.Reviews.Where(x => x.DocumentId == document.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.SectorRecheckComplete, true), ct);
                throw;
            }
        }
    }
}
