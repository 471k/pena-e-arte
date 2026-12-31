using System.Globalization;
using System.Reflection;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Infrastructure.Services.MailKit;

// Brand master 1.0.0 email palette, inline styles only (email clients ignore most stylesheets): headings
// #19161D on the white body (17.89:1); action buttons #863BFF with #F5F1E8 text (4.56:1). Both pass WCAG AA
// 4.5:1. Violet is never used as text: 5.14:1 on white, but 3.48:1 where a client darkens the body to ink.
public class EmailRenderer : IEmailRenderer
{
    private static readonly string _confirmationTemplate =
        LoadEmbeddedTemplate("AppointmentConfirmation.html");

    private static readonly string _appointmentCreatedClientTemplate =
        LoadEmbeddedTemplate("AppointmentCreatedClient.html");

    private static readonly string _appointmentArtistAssignedTemplate =
        LoadEmbeddedTemplate("AppointmentArtistAssigned.html");

    private static readonly string _appointmentAssignedToArtistTemplate =
        LoadEmbeddedTemplate("AppointmentAssignedToArtist.html");

    private static readonly string _staffBookingForArtistTemplate =
        LoadEmbeddedTemplate("StaffBookingForArtist.html");

    private static readonly string _appointmentCreatedStudioTemplate =
        LoadEmbeddedTemplate("AppointmentCreatedStudio.html");

    private static readonly string _designApprovedTemplate =
        LoadEmbeddedTemplate("DesignApproved.html");

    private static readonly string _designChangesRequestedTemplate =
        LoadEmbeddedTemplate("DesignChangesRequested.html");

    private static readonly string _intakeFormSubmittedTemplate =
        LoadEmbeddedTemplate("IntakeFormSubmitted.html");

    private static readonly string _consentFormSignedTemplate =
        LoadEmbeddedTemplate("ConsentFormSigned.html");

    private static readonly string _depositCapturedTemplate =
        LoadEmbeddedTemplate("DepositCaptured.html");

    private static readonly string _paymentRefundedTemplate =
        LoadEmbeddedTemplate("PaymentRefunded.html");

    private static readonly string _depositHoldLostTemplate =
        LoadEmbeddedTemplate("DepositHoldLost.html");

    private static readonly string _studioRegisteredAdminTemplate =
        LoadEmbeddedTemplate("StudioRegisteredAdmin.html");

    private static string LoadEmbeddedTemplate(string fileName)
    {
        Assembly assembly = typeof(EmailRenderer).Assembly;
        string resourceName = $"Pena_e_Arte.Infrastructure.Services.MailKit.Templates.{fileName}";
        using Stream stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException(
                $"Embedded email template '{resourceName}' not found in assembly '{assembly.FullName}'.");
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    }

    public string RenderAppointmentConfirmation(
        string clientFirstName,
        DateTime date,
        int durationMinutes,
        bool showBranding,
        string? depositNote = null)
    {
        Dictionary<string, string> vars = new()
        {
            ["client_first_name"] = clientFirstName,
            ["appointment_date"] = date.ToString("dddd, dd MMMM yyyy 'at' HH:mm", CultureInfo.InvariantCulture),
            ["duration_minutes"] = durationMinutes.ToString(),
            ["show_deposit"] = (depositNote is not null).ToString().ToLowerInvariant(),
            ["deposit_note"] = System.Net.WebUtility.HtmlEncode(depositNote ?? string.Empty),
            ["show_branding"] = showBranding.ToString().ToLowerInvariant(),
        };

        return TemplateRenderer.Render(_confirmationTemplate, vars);
    }

    // TODO(marketing): the words of StaffBookingForArtist.html.
    public string RenderStaffBookingForArtist(
        string artistFirstName,
        string clientFullName,
        DateTime date,
        int durationMinutes,
        string? notes)
    {
        Dictionary<string, string> vars = new()
        {
            ["artist_first_name"] = System.Net.WebUtility.HtmlEncode(artistFirstName),
            ["client_full_name"] = System.Net.WebUtility.HtmlEncode(clientFullName),
            ["appointment_date"] = date.ToString("dddd, dd MMMM yyyy 'at' HH:mm", CultureInfo.InvariantCulture),
            ["duration_minutes"] = durationMinutes.ToString(CultureInfo.InvariantCulture),
            ["notes"] = System.Net.WebUtility.HtmlEncode(notes ?? string.Empty),
            ["show_notes"] = (!string.IsNullOrWhiteSpace(notes)).ToString().ToLowerInvariant(),
        };

        return TemplateRenderer.Render(_staffBookingForArtistTemplate, vars);
    }

    public string RenderAppointmentArtistAssigned(
        string clientFirstName,
        string artistFullName,
        DateTime date,
        string studioName,
        bool showBranding)
    {
        Dictionary<string, string> vars = new()
        {
            ["client_first_name"] = clientFirstName,
            ["artist_full_name"] = artistFullName,
            ["appointment_date"] = date.ToString("dddd, dd MMMM yyyy 'at' HH:mm", CultureInfo.InvariantCulture),
            ["studio_name"] = studioName,
            ["show_branding"] = showBranding.ToString().ToLowerInvariant(),
        };

        return TemplateRenderer.Render(_appointmentArtistAssignedTemplate, vars);
    }

    public string RenderAppointmentAssignedToArtist(
        string artistFirstName,
        string clientFullName,
        DateTime date,
        int durationMinutes,
        string? notes)
    {
        Dictionary<string, string> vars = new()
        {
            ["artist_first_name"] = artistFirstName,
            ["client_full_name"] = clientFullName,
            ["appointment_date"] = date.ToString("dddd, dd MMMM yyyy 'at' HH:mm", CultureInfo.InvariantCulture),
            ["duration_minutes"] = durationMinutes.ToString(),
            ["notes"] = notes ?? string.Empty,
            ["show_notes"] = (notes is not null).ToString().ToLowerInvariant(),
        };

        return TemplateRenderer.Render(_appointmentAssignedToArtistTemplate, vars);
    }

    public string RenderAppointmentCreatedClient(
        string clientFirstName,
        DateTime date,
        int durationMinutes,
        string studioName,
        bool showBranding)
    {
        Dictionary<string, string> vars = new()
        {
            ["client_first_name"] = clientFirstName,
            ["appointment_date"] = date.ToString("dddd, dd MMMM yyyy 'at' HH:mm", CultureInfo.InvariantCulture),
            ["duration_minutes"] = durationMinutes.ToString(),
            ["studio_name"] = studioName,
            ["show_branding"] = showBranding.ToString().ToLowerInvariant(),
        };

        return TemplateRenderer.Render(_appointmentCreatedClientTemplate, vars);
    }

    public string RenderAppointmentCreatedStudio(
        string clientFullName,
        DateTime date,
        int durationMinutes,
        string? notes)
    {
        Dictionary<string, string> vars = new()
        {
            ["client_full_name"] = clientFullName,
            ["appointment_date"] = date.ToString("dddd, dd MMMM yyyy 'at' HH:mm", CultureInfo.InvariantCulture),
            ["duration_minutes"] = durationMinutes.ToString(),
            ["notes"] = notes ?? string.Empty,
            ["show_notes"] = (notes is not null).ToString().ToLowerInvariant(),
        };

        return TemplateRenderer.Render(_appointmentCreatedStudioTemplate, vars);
    }

    public string RenderDesignApproved(
        string artistFirstName,
        string designTitle,
        string? clientNotes,
        bool showBranding)
    {
        Dictionary<string, string> vars = new()
        {
            ["artist_first_name"] = artistFirstName,
            ["design_title"] = designTitle,
            ["client_notes"] = clientNotes ?? string.Empty,
            ["show_branding"] = showBranding.ToString().ToLowerInvariant(),
        };

        return TemplateRenderer.Render(_designApprovedTemplate, vars);
    }

    public string RenderDesignChangesRequested(
        string artistFirstName,
        string designTitle,
        string? clientNotes,
        bool showBranding)
    {
        Dictionary<string, string> vars = new()
        {
            ["artist_first_name"] = artistFirstName,
            ["design_title"] = designTitle,
            ["client_notes"] = clientNotes ?? string.Empty,
            ["show_branding"] = showBranding.ToString().ToLowerInvariant(),
        };

        return TemplateRenderer.Render(_designChangesRequestedTemplate, vars);
    }

    public string RenderIntakeFormSubmitted(
        string studioName,
        string clientFullName,
        string appointmentDate,
        bool showBranding)
    {
        Dictionary<string, string> vars = new()
        {
            ["studio_name"] = studioName,
            ["client_full_name"] = clientFullName,
            ["appointment_date"] = appointmentDate,
            ["show_branding"] = showBranding.ToString().ToLowerInvariant(),
        };

        return TemplateRenderer.Render(_intakeFormSubmittedTemplate, vars);
    }

    public string RenderConsentFormSigned(
        string studioName,
        string clientFullName,
        string appointmentDate,
        bool showBranding)
    {
        Dictionary<string, string> vars = new()
        {
            ["studio_name"] = studioName,
            ["client_full_name"] = clientFullName,
            ["appointment_date"] = appointmentDate,
            ["show_branding"] = showBranding.ToString().ToLowerInvariant(),
        };

        return TemplateRenderer.Render(_consentFormSignedTemplate, vars);
    }

    public string RenderDepositCaptured(
        string clientFirstName,
        string amountFormatted,
        string appointmentDate,
        bool awaitingStudioConfirmation,
        bool showBranding,
        string? exchangeRateLine = null)
    {
        Dictionary<string, string> vars = new()
        {
            ["client_first_name"] = clientFirstName,
            ["amount_formatted"] = amountFormatted,
            ["appointment_date"] = appointmentDate,
            ["awaiting_confirmation"] = awaitingStudioConfirmation.ToString().ToLowerInvariant(),
            ["confirmed"] = (!awaitingStudioConfirmation).ToString().ToLowerInvariant(),
            ["show_branding"] = showBranding.ToString().ToLowerInvariant(),
            ["has_exchange_rate"] = (exchangeRateLine is not null).ToString().ToLowerInvariant(),
            ["exchange_rate_line"] = exchangeRateLine ?? string.Empty,
        };

        return TemplateRenderer.Render(_depositCapturedTemplate, vars);
    }

    public string RenderPaymentRefunded(
        string clientFirstName,
        string amountFormatted,
        bool showBranding,
        string? exchangeRateLine = null)
    {
        Dictionary<string, string> vars = new()
        {
            ["client_first_name"] = clientFirstName,
            ["amount_formatted"] = amountFormatted,
            ["show_branding"] = showBranding.ToString().ToLowerInvariant(),
            ["has_exchange_rate"] = (exchangeRateLine is not null).ToString().ToLowerInvariant(),
            ["exchange_rate_line"] = exchangeRateLine ?? string.Empty,
        };

        return TemplateRenderer.Render(_paymentRefundedTemplate, vars);
    }

    public string RenderDepositHoldLost(
        string clientFullName,
        string amountFormatted,
        string appointmentDate,
        string paymentUrl,
        bool showBranding)
    {
        Dictionary<string, string> vars = new()
        {
            // The client typed their own name; encode it so it can't add markup to the owner's email.
            ["client_full_name"] = System.Net.WebUtility.HtmlEncode(clientFullName),
            ["amount_formatted"] = amountFormatted,
            ["appointment_date"] = appointmentDate,
            ["payment_url"] = paymentUrl,
            ["show_branding"] = showBranding.ToString().ToLowerInvariant(),
        };

        return TemplateRenderer.Render(_depositHoldLostTemplate, vars);
    }

    public string RenderAftercare(
        string clientFirstName,
        string studioName,
        string artistName,
        bool showBranding)
    {
        string branding = showBranding
            ? "<p style=\"text-align:center;font-size:12px;color:#9ca3af\">Powered by TattooOS</p>"
            : "";

        // The steps come from the one shared copy, which the client appointment page also shows (DEC11).
        string steps = string.Join("\n    ", AftercareInstructions.Steps
            .Select(step => $"<li>{System.Net.WebUtility.HtmlEncode(step)}</li>"));

        return $"""
            <!DOCTYPE html>
            <html>
            <head><meta charset="utf-8"><title>Tattoo Aftercare</title></head>
            <body style="font-family:sans-serif;max-width:600px;margin:0 auto;padding:24px">
              <h1 style="color:#19161D">Aftercare Instructions</h1>
              <p>Hi {System.Net.WebUtility.HtmlEncode(clientFirstName)},</p>
              <p>Thank you for your session with {System.Net.WebUtility.HtmlEncode(artistName)} at {System.Net.WebUtility.HtmlEncode(studioName)}!
              Here are your aftercare instructions to keep your new tattoo looking great:</p>
              <ul>
                {steps}
              </ul>
              <p>We hope to see you again soon!</p>
              {branding}
            </body>
            </html>
            """;
    }

    public string RenderEmailVerification(string confirmationUrl) =>
        $"""
        <!DOCTYPE html>
        <html>
        <head><meta charset="utf-8"><title>Confirm your email</title></head>
        <body style="font-family:sans-serif;max-width:600px;margin:0 auto;padding:24px">
          <h1 style="color:#19161D">Confirm your TattooOS account</h1>
          <p>Click the button below to verify your email address:</p>
          <a href="{System.Net.WebUtility.HtmlEncode(confirmationUrl)}" target="_top"
             style="display:inline-block;background:#863BFF;color:#F5F1E8;padding:12px 24px;border-radius:6px;text-decoration:none">
            Confirm Email
          </a>
          <p style="color:#6b7280;font-size:12px;margin-top:24px">
            If you didn't create an account, don't press the button. Until the address is confirmed, nobody can see anything a studio keeps under it.
          </p>
        </body>
        </html>
        """;

    // TODO(marketing): the words.
    public string RenderPasswordRemoved(string provider, string forgotPasswordUrl) =>
        $"""
        <!DOCTYPE html>
        <html>
        <head><meta charset="utf-8"><title>You signed in with {System.Net.WebUtility.HtmlEncode(provider)} for the first time</title></head>
        <body style="font-family:sans-serif;max-width:600px;margin:0 auto;padding:24px">
          <h1 style="color:#19161D">Your email is confirmed</h1>
          <p>You signed in to TattooOS with {System.Net.WebUtility.HtmlEncode(provider)} for the first time, and that confirmed your email address.</p>
          <p>Your account had a password from before. We removed it, because nobody had confirmed this address when it was set,
          and we signed out every other device. You can go on signing in with {System.Net.WebUtility.HtmlEncode(provider)}.</p>
          <p>To have a password again, use "Forgot password":</p>
          <a href="{System.Net.WebUtility.HtmlEncode(forgotPasswordUrl)}" target="_top"
             style="display:inline-block;background:#863BFF;color:#F5F1E8;padding:12px 24px;border-radius:6px;text-decoration:none">
            Set a password
          </a>
        </body>
        </html>
        """;

    public string RenderArtistInvite(string artistFirstName, string studioName, string setPasswordUrl, bool isRejoiningArtist = false) =>
        isRejoiningArtist
        ? $"""
        <!DOCTYPE html>
        <html>
        <head><meta charset="utf-8"><title>You've been added to {System.Net.WebUtility.HtmlEncode(studioName)}</title></head>
        <body style="font-family:sans-serif;max-width:600px;margin:0 auto;padding:24px">
          <h1 style="color:#19161D">Welcome to TattooOS</h1>
          <p>Hi {System.Net.WebUtility.HtmlEncode(artistFirstName)},</p>
          <p>You've been added as an artist at <strong>{System.Net.WebUtility.HtmlEncode(studioName)}</strong>.
          You already have a TattooOS account, so you can sign in with your existing email and password right away —
          just switch to this studio from your account menu.</p>
          <a href="{System.Net.WebUtility.HtmlEncode(setPasswordUrl)}" target="_top"
             style="display:inline-block;background:#863BFF;color:#F5F1E8;padding:12px 24px;border-radius:6px;text-decoration:none;margin:16px 0">
            Reset your password (optional)
          </a>
          <p style="color:#6b7280;font-size:12px;margin-top:24px">
            This link expires in 1 hour and is only needed if you've forgotten your password.
            If you were not expecting this, you can ignore this email.
          </p>
        </body>
        </html>
        """
        : $"""
        <!DOCTYPE html>
        <html>
        <head><meta charset="utf-8"><title>You've been invited to {System.Net.WebUtility.HtmlEncode(studioName)}</title></head>
        <body style="font-family:sans-serif;max-width:600px;margin:0 auto;padding:24px">
          <h1 style="color:#19161D">Welcome to TattooOS</h1>
          <p>Hi {System.Net.WebUtility.HtmlEncode(artistFirstName)},</p>
          <p>You've been added as an artist at <strong>{System.Net.WebUtility.HtmlEncode(studioName)}</strong>.
          Click the button below to set your password and activate your account.</p>
          <a href="{System.Net.WebUtility.HtmlEncode(setPasswordUrl)}" target="_top"
             style="display:inline-block;background:#863BFF;color:#F5F1E8;padding:12px 24px;border-radius:6px;text-decoration:none;margin:16px 0">
            Set your password
          </a>
          <p style="color:#6b7280;font-size:12px;margin-top:24px">
            This link expires in 1 hour. If you were not expecting this invitation, you can ignore this email.
          </p>
        </body>
        </html>
        """;

    public string RenderStudioJoinInvite(string studioName, string city, string manageInvitesUrl) =>
        $"""
        <!DOCTYPE html>
        <html>
        <head><meta charset="utf-8"><title>{System.Net.WebUtility.HtmlEncode(studioName)} wants you to join</title></head>
        <body style="font-family:sans-serif;max-width:600px;margin:0 auto;padding:24px">
          <h1 style="color:#19161D">You've been invited to join a studio</h1>
          <p><strong>{System.Net.WebUtility.HtmlEncode(studioName)}</strong>
          {(string.IsNullOrWhiteSpace(city) ? "" : $"in {System.Net.WebUtility.HtmlEncode(city)} ")}
          has invited you to join as an artist.</p>
          <a href="{System.Net.WebUtility.HtmlEncode(manageInvitesUrl)}" target="_top"
             style="display:inline-block;background:#863BFF;color:#F5F1E8;padding:12px 24px;border-radius:6px;text-decoration:none;margin:16px 0">
            Log in to review this invite
          </a>
          <p style="color:#6b7280;font-size:12px;margin-top:24px">
            Accepting closes your current solo studio (your data is kept, but it becomes
            inaccessible to you as an owner) and makes you an artist at the new studio instead.
            This invite expires in 14 days. If you were not expecting this, you can ignore this
            email or decline it after logging in.
          </p>
        </body>
        </html>
        """;

    public string RenderPasswordReset(string resetUrl) =>
        $"""
        <!DOCTYPE html>
        <html>
        <head><meta charset="utf-8"><title>Reset your password</title></head>
        <body style="font-family:sans-serif;max-width:600px;margin:0 auto;padding:24px">
          <h1 style="color:#19161D">Reset your password</h1>
          <p>We received a request to reset your TattooOS password. Click the button below to choose a new one.</p>
          <a href="{System.Net.WebUtility.HtmlEncode(resetUrl)}" target="_top"
             style="display:inline-block;background:#863BFF;color:#F5F1E8;padding:12px 24px;border-radius:6px;text-decoration:none;margin:16px 0">
            Reset password
          </a>
          <p style="color:#6b7280;font-size:12px;margin-top:24px">
            This link expires in 1 hour. If you did not request a password reset, you can safely ignore this email.
          </p>
        </body>
        </html>
        """;

    public string RenderGuestBookingWelcome(string studioName, string setPasswordUrl, string confirmEmailUrl) =>
        $"""
        <!DOCTYPE html>
        <html>
        <head><meta charset="utf-8"><title>Your booking at {System.Net.WebUtility.HtmlEncode(studioName)}</title></head>
        <body style="font-family:sans-serif;max-width:600px;margin:0 auto;padding:24px">
          <h1 style="color:#19161D">Your booking request was sent!</h1>
          <p><strong>{System.Net.WebUtility.HtmlEncode(studioName)}</strong> has received your booking request and
          will confirm it soon. We've also created an account for you so you can manage this booking.</p>
          <a href="{System.Net.WebUtility.HtmlEncode(setPasswordUrl)}" target="_top"
             style="display:inline-block;background:#863BFF;color:#F5F1E8;padding:12px 24px;border-radius:6px;text-decoration:none;margin:16px 0">
            Set your password
          </a>
          <p>You can also confirm your email address separately:</p>
          <a href="{System.Net.WebUtility.HtmlEncode(confirmEmailUrl)}" target="_top"
             style="display:inline-block;background:#f3f4f6;color:#111827;padding:10px 20px;border-radius:6px;text-decoration:none;margin:8px 0">
            Confirm email
          </a>
          <p style="color:#6b7280;font-size:12px;margin-top:24px">
            Lost this email? Use "Forgot password" on the sign-in page any time with this email address to
            regain access to your account.
          </p>
        </body>
        </html>
        """;

    public string RenderGuestBookingEmailCollision(string studioName, string? resumeUrl = null) =>
        $"""
        <!DOCTYPE html>
        <html>
        <head><meta charset="utf-8"><title>Booking attempt at {System.Net.WebUtility.HtmlEncode(studioName)}</title></head>
        <body style="font-family:sans-serif;max-width:600px;margin:0 auto;padding:24px">
          <h1 style="color:#19161D">Booking attempt at {System.Net.WebUtility.HtmlEncode(studioName)}</h1>
          <p>Someone tried to book an appointment at <strong>{System.Net.WebUtility.HtmlEncode(studioName)}</strong>
          using this email address, which already has an account on TattooOS.</p>
        {(resumeUrl is null ? CollisionSignInParagraph : CollisionResumeBlock(resumeUrl))}
          <p style="color:#6b7280;font-size:12px;margin-top:24px">
            If you don't recognize this activity, no action is needed — nothing was booked or changed
            on your account.
          </p>
        </body>
        </html>
        """;

    private const string CollisionSignInParagraph =
        """
          <p>If that was you, please sign in and book from there — your existing account already has
          everything needed to manage a booking.</p>
        """;

    // C05: the link carries a resume token in its fragment. Nothing is attached to the account until the person
    // follows it AND signs in, which is why the paragraph says to sign in rather than promising the booking is saved.
    private static string CollisionResumeBlock(string resumeUrl) =>
        $"""
          <p>If that was you, you don't have to start again: sign in with this email address and pick up the
          request where you left off.</p>
          <a href="{System.Net.WebUtility.HtmlEncode(resumeUrl)}" style="display:inline-block;background:#863BFF;color:#F5F1E8;padding:12px 24px;border-radius:6px;text-decoration:none">
            Continue your booking request
          </a>
          <p style="color:#6b7280;font-size:13px">What you entered is kept for seven days, except your answer to
          "Anything your artist should know?", because it can hold health details. Nothing is booked until you send the
          request.</p>
        """;

    public string RenderChangeEmailConfirmation(string confirmUrl) =>
        $"""
        <!DOCTYPE html>
        <html>
        <head><meta charset="utf-8"><title>Confirm your new email</title></head>
        <body style="font-family:sans-serif;max-width:600px;margin:0 auto;padding:24px">
          <h1 style="color:#19161D">Confirm your new email address</h1>
          <p>Someone requested to change the email on a TattooOS account to this address. Click the button below to confirm the switch.</p>
          <a href="{System.Net.WebUtility.HtmlEncode(confirmUrl)}" target="_top"
             style="display:inline-block;background:#863BFF;color:#F5F1E8;padding:12px 24px;border-radius:6px;text-decoration:none;margin:16px 0">
            Confirm new email
          </a>
          <p style="color:#6b7280;font-size:12px;margin-top:24px">
            This link expires in 1 hour. If you did not request this change, you can safely ignore this email — your account email will not change.
          </p>
        </body>
        </html>
        """;

    public string RenderEmailChangedNotice(string newEmail) =>
        $"""
        <!DOCTYPE html>
        <html>
        <head><meta charset="utf-8"><title>Your email address was changed</title></head>
        <body style="font-family:sans-serif;max-width:600px;margin:0 auto;padding:24px">
          <h1 style="color:#19161D">Your account email was changed</h1>
          <p>The email address on your TattooOS account was just changed to
          <strong>{System.Net.WebUtility.HtmlEncode(newEmail)}</strong>. You'll need to use that address to sign in from now on.</p>
          <p style="color:#6b7280;font-size:12px;margin-top:24px">
            If you didn't make this change, contact support immediately — someone else may have access to your account.
          </p>
        </body>
        </html>
        """;

    // SIG1: every value is encoded; the device label is built from the User-Agent, which the caller controls.
    public string RenderTwoStepNews(string title, string happened, string next, string signedInDevicesUrl) =>
        $"""
        <!DOCTYPE html>
        <html>
        <head><meta charset="utf-8"><title>{System.Net.WebUtility.HtmlEncode(title)}</title></head>
        <body style="font-family:sans-serif;max-width:600px;margin:0 auto;padding:24px">
          <h1 style="color:#19161D">{System.Net.WebUtility.HtmlEncode(title)}</h1>
          <p>{System.Net.WebUtility.HtmlEncode(happened)}</p>
          <p>{System.Net.WebUtility.HtmlEncode(next)}</p>
          <a href="{System.Net.WebUtility.HtmlEncode(signedInDevicesUrl)}" target="_top"
             style="display:inline-block;background:#863BFF;color:#F5F1E8;padding:12px 24px;border-radius:6px;text-decoration:none;margin:16px 0">
            Open Signed-in devices
          </a>
          <p style="color:#6b7280;font-size:12px;margin-top:24px">
            We send this email to keep your account safe. It can't be turned off.
          </p>
        </body>
        </html>
        """;

    public string RenderNewSignIn(string signedInAt, string deviceLabel, string signedInDevicesUrl) =>
        $"""
        <!DOCTYPE html>
        <html>
        <head><meta charset="utf-8"><title>New sign-in to your TattooOS account</title></head>
        <body style="font-family:sans-serif;max-width:600px;margin:0 auto;padding:24px">
          <h1 style="color:#19161D">New sign-in to your account</h1>
          <p>Your TattooOS account was just signed in to on a device it has not used before.</p>
          <p><strong>When:</strong> {System.Net.WebUtility.HtmlEncode(signedInAt)}<br>
          <strong>Device:</strong> {System.Net.WebUtility.HtmlEncode(deviceLabel)}</p>
          <p>If this was you, you don't need to do anything.</p>
          <p>If this wasn't you, open Signed-in devices, sign that device out, then change your password.</p>
          <a href="{System.Net.WebUtility.HtmlEncode(signedInDevicesUrl)}" target="_top"
             style="display:inline-block;background:#863BFF;color:#F5F1E8;padding:12px 24px;border-radius:6px;text-decoration:none;margin:16px 0">
            Open Signed-in devices
          </a>
          <p style="color:#6b7280;font-size:12px;margin-top:24px">
            We send this email to studio owners and platform admins to keep their accounts safe. It can't be turned off.
          </p>
        </body>
        </html>
        """;

    public string RenderStudioRegisteredAdmin(
        string studioName,
        string city,
        string ownerEmail,
        string? nipt,
        DateTime trialExpiresAtUtc,
        bool hasReferral,
        string studioDetailUrl)
    {
        Dictionary<string, string> vars = new()
        {
            ["studio_name"] = studioName,
            ["city"] = city,
            ["owner_email"] = ownerEmail,
            ["nipt"] = string.IsNullOrWhiteSpace(nipt) ? "Not provided" : nipt,
            ["trial_expires_at"] = trialExpiresAtUtc.ToString("dddd, dd MMMM yyyy", CultureInfo.InvariantCulture),
            ["referral_applied"] = hasReferral ? "Yes" : "No",
            ["studio_detail_url"] = studioDetailUrl,
        };

        return TemplateRenderer.Render(_studioRegisteredAdminTemplate, vars);
    }
}
