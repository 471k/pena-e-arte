using System.Text.Json;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Auth.TwoStep;

/// <summary>One thing that happened to an account's two-step sign-in, in the words of its email.</summary>
// TODO(marketing): all of these words.
public sealed record TwoStepNewsText(string Subject, string Happened, string Next)
{
    private const string NotYou = $"If this wasn't you, reset your password and write to {PlatformContacts.SupportEmail}.";

    public static readonly TwoStepNewsText TurnedOn = new(
        "Two-step sign-in is on",
        "From now on, signing in to your TattooOS account also takes a code from your authenticator app. We signed out every other device.",
        $"Keep your recovery codes somewhere safe: they let you in without your phone. {NotYou}");

    public static readonly TwoStepNewsText Moved = new(
        "Two-step sign-in moved to another app",
        "The codes for your TattooOS account now come from the app you just set up. The one before doesn't work any more, and neither do the old recovery codes. We signed out every other device.",
        NotYou);

    public static readonly TwoStepNewsText TurnedOff = new(
        "Two-step sign-in is off",
        "Signing in to your TattooOS account doesn't ask for a code any more.",
        $"You can switch it on again under Signed-in devices. {NotYou}");

    public static readonly TwoStepNewsText NewCodes = new(
        "You have new recovery codes",
        "You made new recovery codes for your TattooOS account. The old ones don't work any more.",
        NotYou);

    public static readonly TwoStepNewsText TurnedOffByOurTeam = new(
        "Two-step sign-in was switched off",
        "Our team switched off two-step sign-in for your TattooOS account. Signing in doesn't ask for a code any more, and your recovery codes don't work.",
        $"You can switch it on again under Signed-in devices. If you didn't ask us for this, reset your password and write to {PlatformContacts.SupportEmail}.");

    public static readonly TwoStepNewsText TurnedOffOnServer = new(
        "Two-step sign-in was switched off",
        "Two-step sign-in was switched off for your TattooOS account, on our server. Your recovery codes don't work any more, and every device was signed out.",
        $"Sign in with your password and switch it on again under Signed-in devices. {NotYou}");

    public static TwoStepNewsText RecoveryCodeUsed(int left, bool toSignIn) => new(
        "A recovery code was used",
        (toSignIn
            ? "Somebody signed in to your TattooOS account with a recovery code instead of a code from the app. "
            : "Somebody who is signed in to your TattooOS account used a recovery code to set up another app. ")
        + left switch
        {
            0 => "That was the last one.",
            1 => "You have 1 left.",
            _ => $"You have {left} left.",
        },
        $"You can make new ones under Signed-in devices. {NotYou}");
}

/// <summary>AUTH-SECOND-STEP: the audit row and the email about one change. Ids and counts only in both the row and the log.</summary>
public class TwoStepNews(
    IAppDbContext db,
    IIdentityService identity,
    ITwoStepService twoStep,
    IEmailRenderer emailRenderer,
    INotificationService notifications,
    IAppSettings appSettings,
    ILogger<TwoStepNews> logger)
{
    private const string DevicesPath = "/account/devices";

    /// <summary>
    /// A recovery code was right. Records it, and tells the person unless the change it was given for has an email of its
    /// own. Never fails what it was given for: the code is used up, and whoever typed it may have no other way in.
    /// </summary>
    public async Task RecoveryCodeUsedAsync(Guid userId, bool toSignIn, bool tell)
    {
        AuditLogEntry? entry = null;
        int? left = null;
        try
        {
            left = (await twoStep.GetStatusAsync(userId, CancellationToken.None)).RecoveryCodesLeft;
            IReadOnlyList<string> roles = await identity.GetUserRolesAsync(userId, CancellationToken.None);
            entry = AuditLogEntry.Create(
                userId, roles.FirstOrDefault() ?? "none", AuditActions.TwoStepRecoveryCodeUsed, AuditTargetTypes.User, userId, studioId: null,
                JsonSerializer.Serialize(new Dictionary<string, int> { ["left"] = left.Value }));
            db.AuditLogEntries.Add(entry);
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            if (entry is not null) db.AuditLogEntries.Remove(entry); // or the next save would try it again
            logger.LogError("The use of a recovery code of user {UserId} could not be recorded ({ErrorType})", userId, ex.GetType().Name);
        }

        if (tell && left is int count) await TellAsync(userId, TwoStepNewsText.RecoveryCodeUsed(count, toSignIn));
    }

    /// <summary>A failed email never undoes the change: that has happened, and the page has said so. It goes out also when
    /// the browser has gone meanwhile.</summary>
    public async Task TellAsync(Guid userId, TwoStepNewsText news)
    {
        try
        {
            string? email = await identity.GetUserEmailAsync(userId, CancellationToken.None);
            if (string.IsNullOrWhiteSpace(email)) return;
            string body = emailRenderer.RenderTwoStepNews(news.Subject, news.Happened, news.Next, $"{appSettings.BaseUrl}{DevicesPath}");
            await notifications.SendEmailAsync(email, news.Subject, body, CancellationToken.None);
        }
        catch (Exception ex)
        {
            // The type only: a mail error's text can carry the address.
            logger.LogWarning("The email about two-step sign-in could not be sent to user {UserId} ({ErrorType})", userId, ex.GetType().Name);
        }
    }
}
