using FluentValidation;
using Pena_e_Arte.Application.Messaging.Queries;

namespace Pena_e_Arte.Application.Messaging.Validators;

public class SearchMessagesValidator : AbstractValidator<SearchMessagesQuery>
{
    public const int MinLength = 2;
    public const int MaxLength = 100;

    public SearchMessagesValidator()
    {
        RuleFor(x => x.Request.Q)
            .Must(q => q?.Trim().Length is >= MinLength and <= MaxLength)
            .WithName("Search")
            .WithMessage($"Type {MinLength} to {MaxLength} characters to search.");
    }
}
