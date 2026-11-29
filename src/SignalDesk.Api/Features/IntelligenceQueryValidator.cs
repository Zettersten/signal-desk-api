using FastEndpoints;
using FluentValidation;
using SignalDesk.Api.Contracts;

namespace SignalDesk.Api.Features;

public sealed class IntelligenceQueryValidator : Validator<IntelligenceQuery>
{
    public IntelligenceQueryValidator()
    {
        RuleFor(x => x.Limit).InclusiveBetween(1, 100);
        RuleFor(x => x.Category).Must(x => x is null || Wire.Categories.Contains(x));
    }
}
