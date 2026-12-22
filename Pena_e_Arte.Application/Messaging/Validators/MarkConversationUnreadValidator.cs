using FluentValidation;
using Pena_e_Arte.Application.Messaging.Commands;

namespace Pena_e_Arte.Application.Messaging.Validators;

public class MarkConversationUnreadValidator : AbstractValidator<MarkConversationUnreadCommand>
{
    public MarkConversationUnreadValidator() => RuleFor(x => x.ConversationId).NotEmpty();
}
