using FastEndpoints;
using FluentValidation;

namespace SignalDesk.Api.Features;

public sealed class CollectionQueryValidator : Validator<CollectionQuery>
{
    public CollectionQueryValidator()
    {
        RuleFor(x => x.Limit).InclusiveBetween(1, 100);
        RuleFor(x => x.SourceId).MaximumLength(100);
        RuleFor(x => x.State).MaximumLength(50);
    }
}
