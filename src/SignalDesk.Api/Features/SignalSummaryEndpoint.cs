using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using SignalDesk.Api.AI;
using SignalDesk.Api.Contracts;
using SignalDesk.Api.Data;

namespace SignalDesk.Api.Features;

public sealed class SignalSummaryEndpoint(IDbContextFactory<DeskDb> factory, IIntelligenceModel model)
    : Endpoint<SignalSummaryRequest, SignalSummary>
{
    public override void Configure()
    {
        Get("/v1/signals/{id}/summary");
        AllowAnonymous();
        Description(b => b.WithTags("Catalog").Produces<SignalSummary>(200).ProducesProblem(400).ProducesProblem(404).ProducesProblem(503));
        Summary(s =>
        {
            s.Summary = "Get a one-paragraph summary of one signal";
            s.Description = """
                Returns a one-paragraph summary of the signal with the given `id`, as `{ "summary": "..." }`.

                The first request for a signal generates the summary with the configured model and stores it. Later requests return the stored text without calling the model.

                **Failures**
                - `400`: the `id` is not 1-80 letters, digits, hyphens or underscores.
                - `404`: no signal has this `id`, or no summary is available for it.
                - `503`: live AI is disabled or not configured, so a missing summary cannot be generated.
                """;
        });
    }

    public override async Task HandleAsync(SignalSummaryRequest req, CancellationToken ct)
    {
        var summary = await LoadStoredAsync(req.Id, ct) ?? await GenerateAsync(req.Id, ct);
        if (summary is null) { await Send.NotFoundAsync(ct); return; }
        await Send.OkAsync(new(summary), ct);
    }

    private async Task<string?> LoadStoredAsync(string id, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.SignalSummaries.AsNoTracking().Where(x => x.SignalId == id).Select(x => x.Summary).FirstOrDefaultAsync(ct);
    }

    private async Task<string?> GenerateAsync(string id, CancellationToken ct)
    {
        Signal? signal;
        await using (var db = await factory.CreateDbContextAsync(ct)) signal = await SignalLookup.FindAsync(db, id, ct);
        if (signal is null) return null;
        var draft = await model.SummarizeAsync(signal, ct);
        await using var save = await factory.CreateDbContextAsync(ct);
        if (!await save.SignalSummaries.AnyAsync(x => x.SignalId == id, ct))
        {
            save.SignalSummaries.Add(new()
            {
                SignalId = id,
                Summary = draft.Summary,
                CreatedUtc = DateTime.UtcNow
            });
            await save.SaveChangesAsync(ct);
        }
        return draft.Summary;
    }
}
