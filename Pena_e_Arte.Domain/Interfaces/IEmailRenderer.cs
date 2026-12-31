namespace Pena_e_Arte.Domain.Interfaces;

public interface IEmailRenderer
{
    // No booking note: the client's own confirmation doesn't repeat it (5 Dec 2026: a note can hold health details a
    // client typed in the wrong box; the studio and artist emails still carry it, they need it).
    /// <summary><paramref name="depositNote"/>: one more sentence under the time, for a booking made by staff. Without it
    /// the email is exactly the one a client's own booking gets.</summary>
    string RenderAppointmentConfirmation(
        string clientFirstName,
        DateTime date,
        int durationMinutes,
        bool showBranding,
        string? depositNote = null);

    /// <summary>To an artist whose studio put a confirmed appointment into their calendar.</summary>
    string RenderStaffBookingForArtist(
        string artistFirstName,
        string clientFullName,
        DateTime date,
        int durationMinutes,
        string? notes);

    string RenderAppointmentArtistAssigned(
        string clientFirstName,
        string artistFullName,
        DateTime date,
        string studioName,
        bool showBranding);

    string RenderAppointmentAssignedToArtist(
        string artistFirstName,
        string clientFullName,
        DateTime date,
        int durationMinutes,
        string? notes);

    string RenderAppointmentCreatedClient(
        string clientFirstName,
        DateTime date,
        int durationMinutes,
        string studioName,
        bool showBranding);

    string RenderAppointmentCreatedStudio(
        string clientFullName,
        DateTime date,
        int durationMinutes,
        string? notes);

    string RenderDesignApproved(
        string artistFirstName,
        string designTitle,
        string? clientNotes,
        bool showBranding);

    string RenderDesignChangesRequested(
        string artistFirstName,
        string designTitle,
        string? clientNotes,
        bool showBranding);

    string RenderIntakeFormSubmitted(
        string studioName,
        string clientFullName,
        string appointmentDate,
        bool showBranding);

    string RenderConsentFormSigned(
        string studioName,
        string clientFullName,
        string appointmentDate,
        bool showBranding);

    /// <param name="awaitingStudioConfirmation">The appointment is still a request the studio hasn't
    /// confirmed (deposits are paid at booking since C-4): the email says the studio will confirm
    /// instead of "secured".</param>
    /// <param name="exchangeRateLine">For Albanian EUR studios, the frozen rate (MoneyText.BankOfAlbaniaRateLine),
    /// shown as its own line; null shows nothing, as before.</param>
    string RenderDepositCaptured(
        string clientFirstName,
        string amountFormatted,
        string appointmentDate,
        bool awaitingStudioConfirmation,
        bool showBranding,
        string? exchangeRateLine = null);

    /// <param name="exchangeRateLine">As for RenderDepositCaptured: the rate frozen when the client paid.</param>
    string RenderPaymentRefunded(
        string clientFirstName,
        string amountFormatted,
        bool showBranding,
        string? exchangeRateLine = null);

    /// <summary>To the studio owner: a held card deposit can no longer be charged (C-15).</summary>
    string RenderDepositHoldLost(
        string clientFullName,
        string amountFormatted,
        string appointmentDate,
        string paymentUrl,
        bool showBranding);

    string RenderAftercare(
        string clientFirstName,
        string studioName,
        string artistName,
        bool showBranding);

    string RenderEmailVerification(string confirmationUrl);

    /// <summary>After the first Google or Apple sign-in to an account whose email nobody had confirmed: the old password was
    /// removed, and how to set a new one.</summary>
    string RenderPasswordRemoved(string provider, string forgotPasswordUrl);

    /// <summary>
    /// isRejoiningArtist: true when the recipient already has working login credentials (a
    /// previously-removed artist reused for a new studio) — the copy tells them they can sign
    /// in immediately, offering the link only as an optional password reset, rather than
    /// implying (as for a brand-new account) that setting a password is required first.
    /// </summary>
    string RenderArtistInvite(string artistFirstName, string studioName, string setPasswordUrl, bool isRejoiningArtist = false);

    string RenderStudioJoinInvite(string studioName, string city, string manageInvitesUrl);

    string RenderPasswordReset(string resetUrl);

    /// <summary>
    /// Sent once, immediately after a guest checkout booking, carrying BOTH a password-reset
    /// link (Decision #2 — the guest's passwordless first booking; also doubles as their
    /// account-recovery safety net if this email is delayed/lost) and the standard
    /// email-confirmation link.
    /// </summary>
    string RenderGuestBookingWelcome(string studioName, string setPasswordUrl, string confirmEmailUrl);

    /// <summary>
    /// Sent instead of <see cref="RenderGuestBookingWelcome"/> when a guest-checkout email
    /// collides with an existing platform account — the sole disambiguation channel now that
    /// the HTTP response is identical either way (enumeration-resistance fix, 2026-09-01).
    /// C05: with <paramref name="resumeUrl"/>, it also offers to pick the booking up after signing in. Without it
    /// (no draft was saved: an existing claimed draft, a non-client account, or a failed write) the email is the
    /// original one, word for word.
    /// </summary>
    string RenderGuestBookingEmailCollision(string studioName, string? resumeUrl = null);

    string RenderChangeEmailConfirmation(string confirmUrl);

    string RenderEmailChangedNotice(string newEmail);

    /// <summary>
    /// SIG1: "New sign-in to your TattooOS account", to an owner or platform admin whose account was signed in to on a
    /// device it had not used. <paramref name="deviceLabel"/> comes from the User-Agent and is HTML-encoded here.
    /// </summary>
    string RenderNewSignIn(string signedInAt, string deviceLabel, string signedInDevicesUrl);

    /// <summary>AUTH-SECOND-STEP: one change to the account's two-step sign-in, with what to do if it was somebody else.</summary>
    string RenderTwoStepNews(string title, string happened, string next, string signedInDevicesUrl);

    /// <summary>
    /// Sent to every admin account when a new studio registers — never gated by
    /// INotificationPreferenceService (platform-ops notice, not studio-facing).
    /// </summary>
    string RenderStudioRegisteredAdmin(
        string studioName,
        string city,
        string ownerEmail,
        string? nipt,
        DateTime trialExpiresAtUtc,
        bool hasReferral,
        string studioDetailUrl);
}
