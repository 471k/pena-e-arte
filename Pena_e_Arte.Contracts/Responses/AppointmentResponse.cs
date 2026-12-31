namespace Pena_e_Arte.Contracts.Responses;

public record AppointmentResponse(
    Guid Id,
    Guid StudioId,
    Guid? ArtistId,
    Guid ClientId,
    DateTime Date,
    DateTime EndDate,
    int DurationMinutes,
    string Status,
    string DepositStatus,
    decimal DepositAmount,
    string? Notes,
    DateTime CreatedAt,
    string? CancellationReason = null,
    DateTime? AftercareSentAt = null,
    string? ClientName = null,
    IReadOnlyList<string>? ImageUrls = null,   // deprecated — use Attachments (Category-split). Kept for one release to avoid breaking frontend consumers still being migrated (Part 6); mirrors Attachments' Reference-category subset.
    string? ArtistName = null,
    Guid? ClientUserId = null,
    string? TattooDescription = null,
    string? Style = null,
    string? SafetyNotes = null,
    IReadOnlyList<string>? DesiredPlacementLocations = null,
    string? ReferralSource = null,
    string? ReferralSourceOther = null,
    IReadOnlyList<AppointmentAttachmentResponse>? Attachments = null,
    bool PromoCodeApplied = false,
    Guid? ServiceId = null,
    string? ServiceName = null,
    AppointmentSelfServiceResponse? SelfService = null,
    AppointmentReadinessSummaryResponse? Readiness = null);

public record AppointmentAttachmentResponse(string Url, string Category);

/// <summary>
/// The client self-service policy for one appointment, computed by the server
/// (ClientCancellationPolicy) when it is read: the notice window that applies and whether the client
/// still has that much notice. Filled in by the client's own reads, GET /api/v1/appointments/mine and
/// GET /api/v1/appointments/mine/{id}; null elsewhere.
/// The frontend never recomputes it (G-3/G-17). The money detail of a cancellation is in
/// GET /api/v1/appointments/{id}/cancellation-preview.
/// CardPaymentOpensAt (UTC): a deposit is due but the appointment is more than 50 days away, so card payment opens
/// then (POK's 55-day refund window, CardRefundWindow); until then the client can pay cash at the studio. Null when no
/// deposit is due or card payment is open.
/// HasStarted: the appointment has begun, so the client can neither cancel nor move it any more.
/// </summary>
public record AppointmentSelfServiceResponse(
    int NoticeWindowHours, bool IsWithinNoticeWindow, DateTime? CardPaymentOpensAt = null, bool HasStarted = false);

/// <summary>
/// How many of the preparation requirements the appointment's service turns on are met (DEC03),
/// derived when read and never stored. Filled in by GET /api/v1/appointments/mine,
/// GET /api/v1/appointments/mine/{id} and the staff list GET /api/v1/appointments (E04a), all from
/// AppointmentReadinessReader; null elsewhere. Required = 0 means the service configures none, and
/// neither the client nor the artist sees a checklist. The itemised list is
/// GET /api/v1/appointments/mine/{id} for the client and GET /api/v1/appointments/{id}/preparation for staff.
/// </summary>
public record AppointmentReadinessSummaryResponse(int Required, int Satisfied);
