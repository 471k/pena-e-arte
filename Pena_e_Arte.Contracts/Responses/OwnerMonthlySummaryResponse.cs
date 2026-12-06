namespace Pena_e_Arte.Contracts.Responses;

/// <summary>W6: one stored monthly summary. <paramref name="Month"/> is "yyyy-MM" in the studio's time zone.</summary>
public record OwnerMonthlySummaryResponse(
    string Month,
    int DepositsKeptCount,
    decimal DepositsKeptAmount,
    string Currency,
    int DepositsOtherCurrencyCount,
    int AfterHoursBookingsCount,
    int RemindersSentSms,
    int RemindersSentEmail,
    DateTime GeneratedAt);

/// <summary>W6: what an admin re-run of one month did.</summary>
public record OwnerMonthlyRerunResponse(string Month, int Created, int Overwritten);
