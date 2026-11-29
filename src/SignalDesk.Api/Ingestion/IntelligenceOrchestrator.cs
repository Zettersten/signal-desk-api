using Microsoft.Agents.AI.Workflows;
using Microsoft.EntityFrameworkCore;
using SignalDesk.Api.AI;
using SignalDesk.Api.Contracts;
using SignalDesk.Api.Data;

namespace SignalDesk.Api.Ingestion;

public sealed class IntelligenceOrchestrator(
    CatalogStore catalog, IDecisionService decisions, IIntelligenceModel model,
    PublicationService publication, IDbContextFactory<DeskDb> factory)
{
    public async Task ProcessAsync(DocumentRow document, CancellationToken ct)
    {
        var companies = (await catalog.LoadAsync(ct)).Competitors;
        Func<DocumentRow, CancellationToken, ValueTask<PublicationProposal?>> assess = async (doc, token) =>
        {
            var paragraphs = Wire.Decode<Paragraph[]>(doc.ParagraphsJson);
            if (paragraphs.Length == 0) { await publication.ReviewAsync(doc, "No permitted article text.", null, token); return null; }
            var assessment = await decisions.AssessAsync(paragraphs, companies, token);
            if (string.Equals(assessment.Outcome, "irrelevant"))
            {
                await MarkIrrelevantAsync(doc.Id, token);
                return null;
            }
            if (assessment.Outcome is not ("candidate" or "sector-candidate"))
            {
                await publication.ReviewAsync(doc, FormattableString.Invariant($"Ambiguous relevance ({assessment.Relevant:F2}), domain ({assessment.FitsDomain:F2}) or company association ({assessment.Companies.Values.DefaultIfEmpty().Max():F2})."), null, token);
                return null;
            }
            var associated = companies.Where(c => assessment.Companies.TryGetValue(c.Id, out var probability) && probability >= .7).ToArray();
            var draft = await model.TransformAsync(doc, associated, token);
            return new(draft, assessment);
        };
        Func<PublicationProposal?, CancellationToken, ValueTask<string>> verify = async (proposal, token) =>
        {
            if (proposal is null) return "held";
            var paragraphs = Wire.Decode<Paragraph[]>(document.ParagraphsJson);
            var news = proposal with { Draft = proposal.Draft with { Facts = [] } };
            if (string.Equals(proposal.Assessment.Outcome, "sector-candidate", StringComparison.Ordinal))
                return await PublishSectorAsync(document, news, paragraphs, token);
            if (!PublicationService.ValidDraft(news.Draft, paragraphs, companies))
            { await publication.ReviewAsync(document, "Structured proposal failed exact evidence validation; correct its citations before acceptance.", proposal, token); return "review"; }
            if (!proposal.Assessment.Companies.TryGetValue(proposal.Draft.CompetitorId, out var association) || association < .7 ||
                !await decisions.SupportsAsync(paragraphs, news.Draft, token))
            { await publication.ReviewAsync(document, "Claim support or identity validation failed.", proposal, token); return "review"; }
            if (document.PublishedUtc is null)
            { await publication.ReviewAsync(document, "Publication date requires review.", proposal, token); return "review"; }
            await publication.PublishAsync(document.Id, news, false, token);
            if (proposal.Draft.Facts.Length > 0)
                await publication.ReviewAsync(document, "News published; proposed profile facts require separate evidence review.", proposal, token);
            return "published";
        };
        var screen = assess.BindAsExecutor("screen-and-transform");
        var check = verify.BindAsExecutor("verify-and-publish");
        var workflow = new WorkflowBuilder(screen).AddEdge(screen, check).WithOutputFrom(check).Build();
        await ExecuteWorkflowAsync(workflow, document, ct);
    }

    private static async Task ExecuteWorkflowAsync(Workflow workflow, DocumentRow document, CancellationToken ct)
    {
        await using var run = await InProcessExecution.RunAsync(workflow, document, cancellationToken: ct);
        ThrowWorkflowError(run);
    }

    private async Task MarkIrrelevantAsync(string id, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.Documents.Where(x => x.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.State, "irrelevant"), ct);
    }

    private async Task<string> PublishSectorAsync(DocumentRow document, PublicationProposal proposal, Paragraph[] paragraphs, CancellationToken ct)
    {
        if (!SectorPublication.ValidDraft(proposal.Draft, paragraphs) || document.PublishedUtc is null ||
            document.PublishedUtc > DateTime.UtcNow.AddMinutes(5) || !await decisions.SupportsAsync(
                paragraphs.Where(p => proposal.Draft.ParagraphIds.Contains(p.Id, StringComparer.Ordinal)).ToArray(), proposal.Draft, ct))
        {
            await publication.ReviewAsync(document, "Sector claim, citations or publication date require review.", proposal, ct);
            return "review";
        }
        await new SectorPublication(factory, TimeProvider.System).PublishAsync(document.Id, proposal, ct);
        return "published";
    }

    private static void ThrowWorkflowError(Run run)
    {
        var error = run.OutgoingEvents.OfType<WorkflowErrorEvent>().FirstOrDefault();
        if (error?.Exception is { } exception)
        {
            while (exception is System.Reflection.TargetInvocationException { InnerException: { } inner }) exception = inner;
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception).Throw();
        }
        if (error is not null) throw new InvalidOperationException("Intelligence workflow failed.");
    }
}
