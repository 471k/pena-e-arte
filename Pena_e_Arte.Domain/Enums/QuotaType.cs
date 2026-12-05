namespace Pena_e_Arte.Domain.Enums;

/// <summary>
/// Dimensions a Plan can cap. Checked by PlanLimitBehavior against the corresponding
/// Plan.Max* field (null on the Plan = unlimited, no check performed).
/// </summary>
public enum QuotaType
{
    Artists,
    AppointmentsPerMonth,
    [Obsolete("Retired in W3 (2026-12-05): not enforced. SMS are bounded by Plan.MaxSmsPerMonth through ISmsAllowance, which never blocks.")]
    NotificationsPerMonth,
    StorageBytes,
    Locations
}
