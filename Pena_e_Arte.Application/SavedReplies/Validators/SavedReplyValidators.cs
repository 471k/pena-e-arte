using FluentValidation;
using Pena_e_Arte.Application.SavedReplies.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.SavedReplies.Validators;

public class SaveReplyRequestValidator : AbstractValidator<SaveReplyRequest>
{
    public SaveReplyRequestValidator()
    {
        RuleFor(x => x.Title).NotEmpty().WithMessage("Give the reply a title.")
            .MaximumLength(SavedReply.MaxTitleLength).WithMessage($"The title can have at most {SavedReply.MaxTitleLength} characters.");
        RuleFor(x => x.Body).NotEmpty().WithMessage("Write the reply's text.")
            .MaximumLength(SavedReply.MaxBodyLength).WithMessage("The text can have at most 2,000 characters.");
    }
}

public class CreateSavedReplyValidator : AbstractValidator<CreateSavedReplyCommand>
{
    public CreateSavedReplyValidator(ICurrentTenant tenant)
    {
        // The admin passes the policy and has no studio.
        RuleFor(x => x).Must(_ => tenant.IsSet).WithMessage("You need a studio to save a reply.");
        RuleFor(x => x.Request).NotNull().SetValidator(new SaveReplyRequestValidator());
    }
}

public class UpdateSavedReplyValidator : AbstractValidator<UpdateSavedReplyCommand>
{
    public UpdateSavedReplyValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.Request).NotNull().SetValidator(new SaveReplyRequestValidator());
    }
}

public class DeleteSavedReplyValidator : AbstractValidator<DeleteSavedReplyCommand>
{
    public DeleteSavedReplyValidator() => RuleFor(x => x.Id).NotEmpty();
}
