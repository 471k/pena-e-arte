using FluentValidation;
using MediatR;
using Pena_e_Arte.Domain.Exceptions;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>W1 S4c: from <c>PokCancelReplacedSubscriptionJob</c>, the retry of an upgrade's cancel of the subscription it
/// replaced, when POK didn't answer at the switch. Throws while POK still hasn't, so Hangfire retries; does nothing once
/// it's cancelled.</summary>
public record CancelReplacedPokSubscriptionCommand(Guid UpgradeId) : IRequest;

public class CancelReplacedPokSubscriptionValidator : AbstractValidator<CancelReplacedPokSubscriptionCommand>
{
    public CancelReplacedPokSubscriptionValidator()
    {
        RuleFor(c => c.UpgradeId).NotEmpty();
    }
}

public class CancelReplacedPokSubscriptionHandler(PokUpgradeCompletion completion)
    : IRequestHandler<CancelReplacedPokSubscriptionCommand>
{
    public async Task Handle(CancelReplacedPokSubscriptionCommand command, CancellationToken ct)
    {
        if (!await completion.CancelReplacedAsync(command.UpgradeId, ct))
            throw new ServiceUnavailableException("POK hasn't cancelled the replaced subscription yet.");
    }
}
