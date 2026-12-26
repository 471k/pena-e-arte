namespace Pena_e_Arte.Infrastructure.Services;

/// <summary>
/// Data-retention windows, in days. ConsentForms/BodyMaps are founder-confirmed (7 years,
/// the body-art record-retention convention); GracePeriodBeforeHardPurge is the confirmed
/// 30-day soft-delete grace. All configurable via App:RetentionDays.
/// </summary>
public class RetentionOptions
{
    public const string Section = "App:RetentionDays";

    /// <summary>Days after signing before a consent form is soft-deleted. 7 years —
    /// confirmed by founder 2026-08-01 (body-art record-retention convention).</summary>
    public int ConsentForms { get; init; } = 2555;

    /// <summary>Days before body-map data is soft-deleted. 7 years — confirmed by founder
    /// 2026-08-01 (body-art record-retention convention).</summary>
    public int BodyMaps { get; init; } = 2555;

    /// <summary>Days an intake form and its file are kept after the client's last appointment (or after the form's own
    /// date, if that is later: submission, or creation for a form never submitted), then soft-deleted. 7 years, counsel's
    /// signed answer 5.12 (16 Dec 2026, RUN16), replacing RUN13's interim "from submission" basis.</summary>
    public int IntakeForms { get; init; } = 2555;

    /// <summary>Days a tattoo record and its photos are kept after the client's last appointment (or after the record's
    /// CompletedAt, if later), then soft-deleted. 7 years, counsel 5.12 (RUN16).</summary>
    public int TattooRecords { get; init; } = 2555;

    /// <summary>Days a booking photo (AppointmentAttachment) is kept after its appointment's date. 12 months, counsel 5.12
    /// (RUN16).</summary>
    public int BookingPhotos { get; init; } = 365;

    /// <summary>Days a booking photo is kept after its appointment was cancelled (a booking that never took place).
    /// 30 days, counsel 5.12 (RUN16).</summary>
    public int CancelledBookingPhotos { get; init; } = 30;

    /// <summary>Days a photo in a message is kept after it was sent. 12 months, Phi's P2 (22 Dec 2026). The message stays and
    /// says that the photo is no longer kept.</summary>
    public int MessagePhotos { get; init; } = 365;

    /// <summary>Days a support request is kept after it was closed, with its messages. 24 months, Phi's P12 (24 Dec 2026).
    /// An open one is kept until it is closed. Its pictures go earlier (<see cref="SupportRequestPictures"/>), and an erased
    /// client's requests have their own two periods below.</summary>
    public int ClosedSupportRequests { get; init; } = 730;

    /// <summary>Days after an erasure request until the requests the client sent to a studio go. Clause 5 of the Data
    /// Processing Terms: within 10 days. 7, because the job runs once a night and a file that can't be deleted waits for the
    /// next one. Startup refuses more than 9 (SUPPORT-REQUEST-RETENTION, Legal, 24 Dec 2026).</summary>
    public int ErasedClientRequestsToStudio { get; init; } = 7;

    /// <summary>Days after an erasure request until the requests the client sent to TattooOS go. Law 124/2024: at most 30
    /// days. 25, for the same reason; startup refuses more than 29 (SUPPORT-REQUEST-RETENTION, Legal, 24 Dec 2026).</summary>
    public int ErasedClientRequestsToUs { get; init; } = 25;

    /// <summary>Days the pictures in a support request are kept after it was closed. 12 months (Legal, 24 Dec 2026; Phi,
    /// 25 Dec 2026). The request stays and says how many there were.</summary>
    public int SupportRequestPictures { get; init; } = 365;

    /// <summary>Days a file's backup copy is kept after the file is first seen missing from its live bucket (deleted,
    /// erased or purged), then deleted from the backup bucket by R2ExportService. 30 days, counsel 5.11 (3) (RUN16).
    /// The nightly backup sees a removal at its next run, so the copy can outlive the file by up to a day more.</summary>
    public int FileBackups { get; init; } = 30;

    /// <summary>Days a soft-deleted row is retained before the permanent hard purge.
    /// 30 days — confirmed by founder 2026-08-01.</summary>
    public int GracePeriodBeforeHardPurge { get; init; } = 30;
}
