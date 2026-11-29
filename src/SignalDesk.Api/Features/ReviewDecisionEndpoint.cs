using FastEndpoints;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using SignalDesk.Api.AI;
using SignalDesk.Api.Configuration;
using SignalDesk.Api.Contracts;
using SignalDesk.Api.Data;
using SignalDesk.Api.Ingestion;

namespace SignalDesk.Api.Features;

public sealed class ReviewDecisionEndpoint(IDbContextFactory<DeskDb> factory, PublicationService publication,
    CatalogStore catalog, IDecisionService decisions)
    : Endpoint<ReviewDecisionRequest>
{
    public override void Configure()
    {
        Post("/v1/review/items/{id}/decision");
        AllowAnonymous();
        Description(b => b.WithTags("Review").ProducesProblem(400).ProducesProblem(404).ProducesProblem(409));
        Summary(s =>
        {
            s.Summary = "Accept or reject a review item";
            s.Description = """
                Records your decision on one pending item.

                - `accept: true` publishes the proposed signal and its facts. Accepting is atomic: the signal, the facts, and the audit record are saved together, or none are.
                - `accept: false` rejects the item. Nothing is published.

                **Rules**
                - `note` is required (at least 10 characters). Write the reason, because it is kept in the audit trail.
                - Optional `correctedDraft` replaces the proposed title, summary, citations, and facts on acceptance. The original proposal and accepted correction are retained separately. Corrections must cite the stored evidence and pass the support check.
                - An item can be decided only once. A second decision returns `409`.
                - Items without a generated proposal require `correctedDraft`; identity and evidence support are checked before acceptance.

                **Responses:** `204` on success, `400`, `404` if the item does not exist, `409` if it was already decided.
                """;
            s.ExampleRequest = new ReviewDecisionRequest
            {
                Id = "review-doc-ca5b93c3020e032cd315b5840272fc7a2f7603d06f2c7ec3e28b433d0c4249bf",
                Accept = false,
                Note = "Evidence is site navigation and a paywall message. It does not describe a company development."
            };
        });
    }
    public override async Task HandleAsync(ReviewDecisionRequest req, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var review = await db.Reviews.FindAsync([req.Id], ct);
        if (review is null) { await Send.NotFoundAsync(ct); return; }
        if (!string.Equals(review.State, "pending")) { await Send.ResultAsync(TypedResults.Conflict()); return; }
        if (req.Accept)
        {
            var document = await db.Documents.SingleAsync(x => x.Id == review.DocumentId, ct);
            var paragraphs = Wire.Decode<Paragraph[]>(document.ParagraphsJson);
            var companies = (await catalog.LoadAsync(ct)).Competitors;
            var proposal = await ReviewedProposalAsync(review, req, paragraphs, companies, ct);
            if (!PublicationService.ValidDraft(proposal.Draft, paragraphs, companies))
                ThrowError("The proposal requires valid company IDs, paragraph citations, and exact supporting quotes.");
            if (!await decisions.SupportsAsync(paragraphs, proposal.Draft, ct))
                ThrowError("The reviewed proposal is not supported by the stored evidence.");
            await publication.PublishAsync(review.DocumentId, proposal, true, ct,
                review.Id, User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, req.Note, req.CorrectedDraft is not null);
            await Send.NoContentAsync(ct);
            return;
        }
        var reviewer = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? "anonymous";
        var changed = await DatabaseTransaction.RunAsync(factory, "publication", (transactionDb, token) =>
            transactionDb.Reviews.Where(x => x.Id == review.Id && x.State == "pending").ExecuteUpdateAsync(s =>
                s.SetProperty(x => x.State, "rejected").SetProperty(x => x.DecidedUtc, DateTime.UtcNow)
                    .SetProperty(x => x.DecidedBy, reviewer).SetProperty(x => x.DecisionNote, req.Note), token), ct);
        if (changed != 1) { await Send.ResultAsync(TypedResults.Conflict()); return; }
        await Send.NoContentAsync(ct);
    }

    private async Task<PublicationProposal> ReviewedProposalAsync(ReviewRow review, ReviewDecisionRequest request,
        Paragraph[] paragraphs, Competitor[] companies, CancellationToken ct)
    {
        if (review.ProposalJson is not null)
        {
            var original = Wire.Decode<PublicationProposal>(review.ProposalJson);
            return request.CorrectedDraft is null ? original : original with { Draft = request.CorrectedDraft };
        }
        if (request.CorrectedDraft is null) ThrowError("Supply an evidence-grounded corrected draft for this held document.");
        var assessment = await decisions.AssessAsync(paragraphs, companies, ct);
        if (!assessment.Companies.TryGetValue(request.CorrectedDraft.CompetitorId, out var association) || association < .7)
            ThrowError("The selected company is not supported by this evidence.");
        return new(request.CorrectedDraft, assessment);
    }
}
