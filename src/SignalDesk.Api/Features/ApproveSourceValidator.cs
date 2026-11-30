using FastEndpoints;
using FluentValidation;

namespace SignalDesk.Api.Features;

public sealed class ApproveSourceValidator : Validator<ApproveSourceRequest>
{
    public ApproveSourceValidator()
    {
        RuleFor(x => x.Kind)
            .Must(k => k is "search" or "rss" or "newsroom")
            .WithMessage("Choose search, rss or newsroom.");
        RuleFor(x => x.RightsAcknowledgement)
            .NotEmpty().MaximumLength(4000)
            .Must(r => r is not null && r.Trim().Length >= 20)
            .WithMessage("Record the source access and redistribution approval.");
        RuleFor(x => x.IntervalMinutes).InclusiveBetween(30, 10080).When(x => x.IntervalMinutes.HasValue);
        RuleFor(x => x.LookbackDays).InclusiveBetween(1, 90).When(x => x.LookbackDays.HasValue);
        RuleFor(x => x.MaxDocumentsPerRun).InclusiveBetween(1, 20).When(x => x.MaxDocumentsPerRun.HasValue);
    }
}
