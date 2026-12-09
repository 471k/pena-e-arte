namespace Pena_e_Arte.Contracts.Responses;

public record PlanUsageDimensionResponse(double Current, int? Max);

public record PlanUsageResponse(
    string PlanName,
    PlanUsageDimensionResponse Artists,
    PlanUsageDimensionResponse AppointmentsPerMonth,
    // Retired in W3: always { Current 0, Max null }. Kept one release so an owner tab still running the
    // previous bundle doesn't break; read SmsPerMonth.
    PlanUsageDimensionResponse NotificationsPerMonth,
    PlanUsageDimensionResponse StorageGb,
    PlanUsageDimensionResponse Locations,
    // W3: SMS sent this calendar month (UTC) against the plan's allowance; Max null = unlimited, 0 = none.
    PlanUsageDimensionResponse SmsPerMonth,
    // FU10: true while the studio has no plan yet (its trial): SMS is capped at the trial allowance, nothing else is.
    bool IsTrial = false,
    // E9 gap 1 (9 Dec 2026): the studio's stored bytes have reached its plan's storage limit (the same whole-byte
    // check that refuses staff uploads; StorageGb is rounded for display). Clients can still upload booking photos.
    bool StorageOverCap = false);
