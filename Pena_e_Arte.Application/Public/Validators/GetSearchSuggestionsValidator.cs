using FluentValidation;
using Pena_e_Arte.Application.Public.Queries;

namespace Pena_e_Arte.Application.Public.Validators;

// The bounds of an anonymous caller's read (architecture.md "AllowAnonymous Exceptions"): 2 to 60 characters
// once trimmed; the handler caps the answer at 5 artists. The messages never repeat the text.
public class GetSearchSuggestionsValidator : AbstractValidator<GetSearchSuggestionsQuery>
{
    public const int MinLength = 2;
    public const int MaxLength = 60;

    public GetSearchSuggestionsValidator()
    {
        RuleFor(x => x.Q)
            .Cascade(CascadeMode.Stop)
            .Must(q => !string.IsNullOrWhiteSpace(q))
            .WithMessage("Type something to search for.")
            .Must(q => q.Trim().Length is >= MinLength and <= MaxLength)
            .WithMessage($"A search is {MinLength} to {MaxLength} characters.");
    }
}
