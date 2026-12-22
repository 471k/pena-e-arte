using FluentValidation;
using Pena_e_Arte.Application.Messaging.Commands;

namespace Pena_e_Arte.Application.Messaging.Validators;

public class ReopenConversationValidator : AbstractValidator<ReopenConversationCommand>
{
    public ReopenConversationValidator() => RuleFor(x => x.ConversationId).NotEmpty();
}
