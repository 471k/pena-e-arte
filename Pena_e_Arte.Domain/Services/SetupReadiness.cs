namespace Pena_e_Arte.Domain.Services;

/// <summary>
/// Where one area of a studio's setup stands (E05a, O02). Three states, not two: a default that
/// registration created is neither missing nor proof the owner looked at it.
/// </summary>
public enum SetupAreaState
{
    /// <summary>Nothing exists for this area yet.</summary>
    NotConfigured,

    /// <summary>Registration filled this in for the owner, and the owner hasn't confirmed it.</summary>
    DefaultUnreviewed,

    /// <summary>The owner set this up, or confirmed the default.</summary>
    Reviewed,
}

/// <summary>
/// The setup checklist's derivation, kept pure so every state is unit-testable. Two areas can be in
/// <see cref="SetupAreaState.DefaultUnreviewed"/>: opening hours (registration seeds a Mon–Fri
/// schedule) and the artist pay model (every studio starts on Commission with no rate, A07a).
/// Registration never creates an artist or a deposit rule, so one existing means the owner made it. An artist counts
/// only once clients can book them (<see cref="Artists"/>).
/// </summary>
public static class SetupReadiness
{
    /// <summary>Why <see cref="Artists"/> isn't done although the studio has an artist.</summary>
    public const string NoWorkingHours = "NoWorkingHours";

    /// <summary>
    /// The first artist (STUDIO-ARTIST-BOOK, 23 Dec 2026). Done once clients can book someone: an active artist with at
    /// least one working day, the same rule as the public pages' Book button. With an artist but no working day it
    /// stays open, and the detail says which of the two is missing.
    /// </summary>
    public static (SetupAreaState State, string? Detail) Artists(bool anyActiveArtist, bool anyWorkingDay) =>
        anyWorkingDay ? (SetupAreaState.Reviewed, null)
        : anyActiveArtist ? (SetupAreaState.NotConfigured, NoWorkingHours)
        : (SetupAreaState.NotConfigured, null);

    /// <summary>
    /// Areas whose rows only the owner can create (services, deposit rules): there is no seeded
    /// default to tell apart, so existence is the honest measure.
    /// </summary>
    public static SetupAreaState OwnerCreated(bool anyExist) =>
        anyExist ? SetupAreaState.Reviewed : SetupAreaState.NotConfigured;

    /// <summary>
    /// STUDIO-PAGE (22 Dec 2026): how many photos the artists with a public page need between them before "Add photos of
    /// your work" is done.
    /// </summary>
    public const int PortfolioPhotosWanted = 6;

    /// <summary>
    /// Opening hours. No rows is not configured whatever else is true. Rows with no confirmation are
    /// registration's default. Once confirmed they stay reviewed, including after later edits, because
    /// every edit goes through the hours form and confirms them again.
    /// </summary>
    public static SetupAreaState Hours(bool anyHoursRows, DateTime? hoursReviewedAt) =>
        !anyHoursRows ? SetupAreaState.NotConfigured
        : hoursReviewedAt is null ? SetupAreaState.DefaultUnreviewed
        : SetupAreaState.Reviewed;

    /// <summary>
    /// How artists get paid (A07a). Never <see cref="SetupAreaState.NotConfigured"/>: unlike hours, a
    /// studio always has an arrangement (Commission from registration), it just may not be reviewed.
    /// Reviewed once the owner saved the pay-model form, which refuses terms that can't give a share,
    /// so Reviewed always means a share can be worked out. Whether the studio has artists other than
    /// the owner doesn't change the state: a solo owner sets it in one step, and it applies to them as
    /// soon as anyone joins.
    /// </summary>
    public static SetupAreaState PayModel(DateTime? payModelReviewedAt) =>
        payModelReviewedAt is null ? SetupAreaState.DefaultUnreviewed : SetupAreaState.Reviewed;

    /// <summary>
    /// Sharing the booking page (OWNER-DASHBOARD, 21 Dec 2026). Nothing is set for the owner, so there is no
    /// default to review: done once they copied the link, downloaded the QR code or said they had shared it.
    /// </summary>
    public static SetupAreaState BookingPage(DateTime? bookingPageSharedAt) =>
        bookingPageSharedAt is null ? SetupAreaState.NotConfigured : SetupAreaState.Reviewed;
}
