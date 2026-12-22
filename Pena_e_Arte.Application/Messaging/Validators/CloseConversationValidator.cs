using FluentValidation;
using Pena_e_Arte.Application.Messaging.Commands;

namespace Pena_e_Arte.Application.Messaging.Validators;

public class CloseConversationValidator : AbstractValidator<CloseConversationCommand>
{
    public CloseConversationValidator() => RuleFor(x => x.ConversationId).NotEmpty();
}
