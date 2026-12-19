using FluentValidation;
using Pena_e_Arte.Application.Public.Queries;

namespace Pena_e_Arte.Application.Public.Validators;

/// <summary>The messages never repeat what was sent: the request is anonymous and may hold a search text.</summary>
public class GetPortfolioFeedQueryValidator : AbstractValidator<GetPortfolioFeedQuery>
{
    public GetPortfolioFeedQueryValidator()
    {
        RuleFor(x => x.Sort)
            .Must(sort => sort is null or GetPortfolioFeedQuery.SortNewest or GetPortfolioFeedQuery.SortNearest)
            .WithMessage("Sort must be \"newest\" or \"nearest\".");

        When(x => x.Sort == GetPortfolioFeedQuery.SortNearest, () =>
        {
            RuleFor(x => x.Lat).NotNull().WithMessage("Sorting by nearest needs a latitude.");
            RuleFor(x => x.Lng).NotNull().WithMessage("Sorting by nearest needs a longitude.");
        });
    }
}
