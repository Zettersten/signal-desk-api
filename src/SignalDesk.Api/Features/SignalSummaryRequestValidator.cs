using FastEndpoints;
using FluentValidation;

namespace SignalDesk.Api.Features;

public sealed class SignalSummaryRequestValidator : Validator<SignalSummaryRequest>
{
    public SignalSummaryRequestValidator()
    {
        RuleFor(x => x.Id)
            .Matches("^[a-zA-Z0-9_-]{1,80}$")
            .WithMessage("Signal ids use 1-80 letters, digits, hyphens or underscores.");
    }
}
