using FluentValidation;
using Pena_e_Arte.Application.Files;
using Pena_e_Arte.Application.SupportAssistant.Commands;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.Application.SupportAssistant.Validators;

public class SendSupportMessageValidator : AbstractValidator<SendSupportMessageCommand>
{
    public SendSupportMessageValidator()
    {
        RuleFor(x => x.Text)
            .NotEmpty().WithMessage("Write a message first.")
            .MaximumLength(SupportMessage.MaxPersonText).WithMessage("Your message is too long. Keep it under 2,000 characters.");
        RuleFor(x => x.Route)
            .Must(route => route!.StartsWith('/')).WithMessage("The page must start with /.")
            .MaximumLength(SupportPagePattern.MaxLength).WithMessage("The page is too long.")
            .When(x => x.Route is not null);
        RuleFor(x => x.Guest).SetValidator(new SupportGuestValidator()!).When(x => x.Guest is not null);
    }
}

public class StartSupportConversationValidator : AbstractValidator<StartSupportConversationCommand>
{
    public StartSupportConversationValidator() =>
        RuleFor(x => x.Guest).SetValidator(new SupportGuestValidator()!).When(x => x.Guest is not null);
}

public class PresignSupportScreenshotValidator : AbstractValidator<PresignSupportScreenshotCommand>
{
    public PresignSupportScreenshotValidator()
    {
        RuleFor(x => x.Request.ContentType)
            .Must(type => type is not null && SupportScreenshots.ExtensionsByContentType.ContainsKey(type))
            .WithMessage(SupportScreenshots.NotAPicture);
        RuleFor(x => x.Request.SizeBytes).MustBeAnAllowedFileSize();
        RuleFor(x => x.Guest).SetValidator(new SupportGuestValidator()!).When(x => x.Guest is not null);
    }
}

public class RateSupportMessageValidator : AbstractValidator<RateSupportMessageCommand>
{
    public RateSupportMessageValidator()
    {
        RuleFor(x => x.MessageId).NotEmpty().WithMessage("Say which answer you mean.");
        RuleFor(x => x.Guest).SetValidator(new SupportGuestValidator()!).When(x => x.Guest is not null);
    }
}

/// <summary>A token of ours is 64 characters. Anything much longer isn't one, and isn't worth hashing.</summary>
public class SupportGuestValidator : AbstractValidator<SupportGuest>
{
    public SupportGuestValidator() =>
        RuleFor(x => x.SessionToken).MaximumLength(100).WithMessage("That chat can't be found.");
}
