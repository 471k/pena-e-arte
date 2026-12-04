using FluentValidation;
using Pena_e_Arte.Application.Payments.Commands;

namespace Pena_e_Arte.Application.Payments.Validators;

public class DisconnectPokAccountValidator : AbstractValidator<DisconnectPokAccountCommand>
{
    public DisconnectPokAccountValidator()
    {
        RuleFor(x => x.StudioId).NotEmpty();
        RuleFor(x => x.ConfirmRefundableCount).GreaterThanOrEqualTo(0).When(x => x.ConfirmRefundableCount.HasValue);
    }
}
