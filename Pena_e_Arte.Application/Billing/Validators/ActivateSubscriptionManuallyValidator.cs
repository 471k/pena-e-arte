using FluentValidation;
using Pena_e_Arte.Application.Billing.BillingDetails;
using Pena_e_Arte.Application.Billing.Commands;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Application.Billing.Validators;

public class ActivateSubscriptionManuallyValidator
    : AbstractValidator<ActivateSubscriptionManuallyCommand>
{
    public ActivateSubscriptionManuallyValidator()
    {
        RuleFor(x => x.StudioId).NotEmpty();
        RuleFor(x => x.PlanId).NotEmpty();
        RuleFor(x => x.Note).MaximumLength(500).When(x => x.Note is not null);
        RuleFor(x => x.BillingDetails!).SetValidator(new UpdateBillingDetailsRequestValidator()).When(x => x.BillingDetails is not null);
        // RUN18 add-on: a value, when given, is one of the two names. Required for a paid plan: the handler checks that,
        // since only it knows the plan's price.
        RuleFor(x => x.PaymentMethod)
            .Must(m => ParsePaymentMethod(m) is not null)
            .When(x => !string.IsNullOrWhiteSpace(x.PaymentMethod))
            .WithMessage(PaymentMethodRequired);
    }

    public const string PaymentMethodRequired = "Choose how the studio paid: cash or bank transfer.";

    /// <summary>"Cash" or "BankTransfer" (case ignored); null for anything else, numbers included.</summary>
    public static ManualPaymentMethod? ParsePaymentMethod(string? value) =>
        value?.Trim() switch
        {
            { } v when v.Equals(nameof(ManualPaymentMethod.Cash), StringComparison.OrdinalIgnoreCase) => ManualPaymentMethod.Cash,
            { } v when v.Equals(nameof(ManualPaymentMethod.BankTransfer), StringComparison.OrdinalIgnoreCase) => ManualPaymentMethod.BankTransfer,
            _ => null,
        };
}
