using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SignalDesk.Api.AI;
using SignalDesk.Api.Contracts;
using SignalDesk.Api.Data;

namespace SignalDesk.Api.Ingestion;

public sealed class SectorPublication(IDbContextFactory<DeskDb> factory, TimeProvider clock)
{
    public static bool ValidDraft(SignalDraft draft, Paragraph[] paragraphs) =>
        draft.CompetitorId.Length == 0 && draft.Facts.Length == 0 &&
        !string.IsNullOrWhiteSpace(draft.Title) && draft.Title.Length <= 500 && !draft.Title.Contains('<') &&
        !string.IsNullOrWhiteSpace(draft.Summary) && draft.Summary.Length <= 3000 && !draft.Summary.Contains('<') &&
        draft.ParagraphIds.Length > 0 && draft.ParagraphIds.All(id => paragraphs.Any(p => string.Equals(p.Id, id, StringComparison.Ordinal)));

    public async Task PublishAsync(string documentId, PublicationProposal proposal, CancellationToken ct)
    {
        await DatabaseTransaction.RunAsync(factory, "publication", async (db, token) =>
        {
            var document = await db.Documents.Include(x => x.Source).ThenInclude(x => x.Publisher).SingleAsync(x => x.Id == documentId, token);
            var paragraphs = Wire.Decode<Paragraph[]>(document.ParagraphsJson);
            var now = clock.GetUtcNow().UtcDateTime;
            if (!string.Equals(proposal.Assessment.Outcome, "sector-candidate", StringComparison.Ordinal) ||
                !Wire.Categories.Contains(proposal.Assessment.Category) || !ValidDraft(proposal.Draft, paragraphs) ||
                document.PublishedUtc is null || document.PublishedUtc > now.AddMinutes(5))
                throw new InvalidOperationException("Sector publication requires supported identity-free news and a publication date.");
            if (await db.SectorSignals.AnyAsync(x => x.DocumentId == documentId, token)) return false;
            if (await db.Signals.AnyAsync(x => x.DocumentId == documentId, token)) return false;
            var review = await db.Reviews.SingleOrDefaultAsync(x => x.DocumentId == documentId, token);
            if (review is not null && !string.Equals(review.State, "pending", StringComparison.Ordinal)) return false;
            var date = document.PublishedUtc.Value;
            var day = string.Equals(document.DatePrecision, "day", StringComparison.Ordinal);
            var signal = new Signal($"sector-{document.Id}", "", document.Source.PublisherId, "Sector intelligence", document.Source.Publisher.Name,
                proposal.Draft.Title, proposal.Draft.Summary, paragraphs,
                day ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : date.ToString("O", CultureInfo.InvariantCulture),
                proposal.Assessment.Category, Math.Clamp(25 + proposal.Assessment.Significance * 20, 0, 100),
                day ? "Date only" : date.ToString("HH:mm", CultureInfo.InvariantCulture), "S", "blue",
                document.CanonicalUrl, document.DatePrecision, document.Availability, "sector", await ArticleImages.StoredAsync(db, documentId, token));
            db.SectorSignals.Add(new()
            {
                Id = signal.Id,
                DocumentId = documentId,
                PublishedUtc = date,
                CreatedUtc = now,
                Category = signal.Category,
                PayloadJson = Wire.Encode(signal)
            });
            document.State = "published";
            if (review is not null)
            {
                review.State = "sector-published";
                review.CorrectedProposalJson = Wire.Encode(proposal);
                review.DecidedUtc = now;
                review.DecidedBy = "scheduled-sector-validation";
                review.DecisionNote = "High mission/domain relevance, no watched-company association, exact citations and support checks passed.";
            }
            await db.SaveChangesAsync(token);
            return true;
        }, ct);
    }
}
