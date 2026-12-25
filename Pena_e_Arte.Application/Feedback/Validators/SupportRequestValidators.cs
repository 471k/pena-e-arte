using FluentValidation;
using Pena_e_Arte.Application.Feedback.Commands;
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Application.SupportAssistant.Validators;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Application.Feedback.Validators;

internal static class SupportRequestText
{
    /// <summary>The same limits as the form had before 17.1.</summary>
    public static IRuleBuilderOptions<T, string> IsARequestText<T>(this IRuleBuilder<T, string> text) => text
        .NotEmpty().WithMessage("Say what you need help with.")
        .Must(t => t is null || t.Trim().Length >= 10).WithMessage("Tell us a bit more, at least 10 characters.")
        .MaximumLength(2000).WithMessage("That's too long. Keep it under 2,000 characters.");

    public static IRuleBuilderOptions<T, IReadOnlyList<Guid>?> AreFewPictures<T>(this IRuleBuilder<T, IReadOnlyList<Guid>?> ids) => ids
        .Must(i => i is null || i.Count <= SupportScreenshots.MaxPerRequest)
        .WithMessage($"You can send up to {SupportScreenshots.MaxPerRequest} pictures.");
}

public class SendSupportRequestValidator : AbstractValidator<SendSupportRequestCommand>
{
    public SendSupportRequestValidator()
    {
        RuleFor(x => x.Text).IsARequestText();
        RuleFor(x => x.Category).IsEnumName(typeof(SupportCategory), caseSensitive: false).WithMessage("Pick what it's about.");
        RuleFor(x => x.Reader).IsEnumName(typeof(SupportRoute), caseSensitive: false).WithMessage("Pick who should read this.");
        RuleFor(x => x.ScreenshotIds).AreFewPictures();
    }
}

public class SendGuestSupportRequestValidator : AbstractValidator<SendGuestSupportRequestCommand>
{
    private const string NotAnAddress = "That doesn't look like an email address.";

    public SendGuestSupportRequestValidator()
    {
        RuleFor(x => x.Text).IsARequestText();
        RuleFor(x => x.Email)
            .NotEmpty().WithMessage("Leave an email address, so we can answer.")
            .MaximumLength(FeedbackReport.MaxGuestEmailLength).WithMessage("That email address is too long.")
            .EmailAddress().WithMessage(NotAnAddress)
            // EmailAddress() lets a line break through, and this goes into an email's address line.
            .Must(e => e is null || !e.Trim().Any(c => char.IsWhiteSpace(c) || char.IsControl(c))).WithMessage(NotAnAddress);
        RuleFor(x => x.Consent).Equal(true).WithMessage("Tick the box, so we may use your email to answer.");
        RuleFor(x => x.ScreenshotIds).AreFewPictures();
        RuleFor(x => x.Guest).SetValidator(new SupportGuestValidator());
    }
}

public class MarkSupportRequestReadValidator : AbstractValidator<MarkSupportRequestReadCommand>
{
    public MarkSupportRequestReadValidator() => RuleFor(x => x.RequestId).NotEmpty().WithMessage("Say which request you mean.");
}
