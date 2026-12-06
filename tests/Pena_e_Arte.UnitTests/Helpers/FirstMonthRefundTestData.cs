using Pena_e_Arte.Application.Billing.PokSubscriptions;

namespace Pena_e_Arte.UnitTests.Helpers;

/// <summary>W1 S4d: the first-month refund switch for tests. <see cref="Off"/> is every deployment today.</summary>
internal sealed class FirstMonthRefundTestData(bool enabled) : IFirstMonthRefund
{
    public static IFirstMonthRefund Off { get; } = new FirstMonthRefundTestData(false);
    public static IFirstMonthRefund On { get; } = new FirstMonthRefundTestData(true);

    public bool Enabled => enabled;
}
