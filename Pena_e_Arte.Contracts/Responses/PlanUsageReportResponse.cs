namespace Pena_e_Arte.Contracts.Responses;

public record StudioPlanUsageRow(
    Guid StudioId, string StudioName, string PlanName,
    int ArtistCount, int? MaxArtists,
    int AppointmentsThisMonth, int? MaxAppointmentsPerMonth,
    int SmsThisMonth, int? MaxSmsPerMonth, // W3: successful SMS this UTC month vs the plan's allowance
    double StorageGbUsed, int? MaxStorageGb);

public record PlanUsageReportResponse(List<StudioPlanUsageRow> Studios);
