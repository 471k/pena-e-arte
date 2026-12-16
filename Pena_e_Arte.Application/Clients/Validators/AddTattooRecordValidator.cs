using FluentValidation;
using Pena_e_Arte.Application.Clients.Commands;
using Pena_e_Arte.Application.Files;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Clients.Validators;

public class AddTattooRecordValidator : AbstractValidator<AddTattooRecordCommand>
{
    public AddTattooRecordValidator(IR2Service r2, ICurrentTenant tenant)
    {
        RuleFor(x => x.ClientId).NotEmpty();
        RuleFor(x => x.Request.ArtistId).NotEmpty();
        RuleFor(x => x.Request.Description).NotEmpty().MaximumLength(2000);
        RuleFor(x => x.Request.BodyLocation).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Request.PhotoUrls)
            .NotNull()
            .Must(urls => urls.Count <= 10)
            .WithMessage("A tattoo record can have at most 10 photos.");
        RuleForEach(x => x.Request.PhotoUrls)
            .NotEmpty()
            .MaximumLength(2048)
            .Must(url => r2.IsStudioReference(url, tenant.StudioId))
            .WithMessage("Each photo URL must reference a valid storage URL.");
        RuleFor(x => x.Request.CompletedAt).LessThanOrEqualTo(_ => DateTime.UtcNow);
    }
}
