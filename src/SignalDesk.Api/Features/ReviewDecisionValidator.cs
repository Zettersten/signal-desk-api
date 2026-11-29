using FastEndpoints;
using FluentValidation;

namespace SignalDesk.Api.Features;

public sealed class ReviewDecisionValidator : Validator<ReviewDecisionRequest>
{
    public ReviewDecisionValidator()
    {
        RuleFor(x => x.Note)
            .NotEmpty().MaximumLength(2000)
            .Must(n => n is not null && n.Trim().Length >= 10)
            .WithMessage("Record a review rationale.");
        RuleFor(x => x.CorrectedDraft).Null().When(x => !x.Accept);
        When(x => x.CorrectedDraft is not null, () =>
        {
            RuleFor(x => x.CorrectedDraft!.Title).NotEmpty().MaximumLength(500);
            RuleFor(x => x.CorrectedDraft!.Summary).NotEmpty().MaximumLength(3000);
            RuleFor(x => x.CorrectedDraft!.CompetitorId).NotEmpty();
            RuleFor(x => x.CorrectedDraft!.ParagraphIds).NotEmpty();
            RuleFor(x => x.CorrectedDraft!.Facts).NotNull().Must(facts => facts is { Length: <= 20 });
        });
    }
}
