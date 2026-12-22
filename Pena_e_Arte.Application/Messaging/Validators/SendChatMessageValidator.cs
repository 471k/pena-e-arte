using FluentValidation;
using Pena_e_Arte.Application.Messaging.Commands;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Messaging.Validators;

public class SendChatMessageValidator : AbstractValidator<SendChatMessageCommand>
{
    // Only what the page lays the photo out with; the app sends nothing over 2,048.
    private const int MaxSide = 20_000;

    public SendChatMessageValidator(ICurrentTenant currentTenant)
    {
        RuleFor(x => x)
            .Must(_ => currentTenant.IsSet)
            .WithName("Studio")
            .WithMessage("You need to belong to a studio to send messages.");

        RuleFor(x => x.Request.Body)
            .NotEmpty().When(x => x.Request.Photos is not { Count: > 0 }, ApplyConditionTo.CurrentValidator).WithMessage("Message cannot be empty.")
            .MaximumLength(2000).WithMessage("Message must be at most 2000 characters.");

        RuleFor(x => x.Request.AppointmentId)
            .NotEqual(Guid.Empty).WithMessage("Appointment id is invalid.")
            .When(x => x.Request.AppointmentId.HasValue);

        RuleFor(x => x.Request.ClientMessageId)
            .NotEqual(Guid.Empty).WithMessage("Message id is invalid.")
            .When(x => x.Request.ClientMessageId.HasValue);

        RuleFor(x => x.Request.Photos)
            .Must(photos => photos is null || photos.Count <= MessagePhotoRules.MaxPhotos).WithMessage(MessagePhotoRules.TooManyMessage)
            .Must(photos => photos is null || photos.Select(p => p.Url).Distinct(StringComparer.Ordinal).Count() == photos.Count)
            .WithMessage("The same photo is in the message twice.");
        RuleForEach(x => x.Request.Photos).ChildRules(photo =>
        {
            photo.RuleFor(p => p.Url).NotEmpty().MaximumLength(2048);
            photo.RuleFor(p => p.Width).InclusiveBetween(1, MaxSide);
            photo.RuleFor(p => p.Height).InclusiveBetween(1, MaxSide);
        });
    }
}
