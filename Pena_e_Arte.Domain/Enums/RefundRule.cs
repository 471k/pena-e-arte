namespace Pena_e_Arte.Domain.Enums;

/// <summary>How a SubscriptionRefund's amount was decided. YearlyFormula is the default,
/// self-service path (YearlyRefundCalculator); AdminFull/AdminNone are an admin override that
/// requires a reason. UpgradeUnusedDays (W1 S4c, D15): the unused days of a monthly POK charge
/// when the owner upgrades (amount paid × unused days ÷ days in the period, rounded down).
/// FirstMonth (W1 S4d, D21; dormant behind Billing:FirstMonthRefund:Enabled): the studio's first POK charge in full,
/// once per studio, when it cancels during its first paid period.</summary>
public enum RefundRule
{
    YearlyFormula,
    AdminFull,
    AdminNone,
    UpgradeUnusedDays,
    FirstMonth,
}
