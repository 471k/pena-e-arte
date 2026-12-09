using System.Globalization;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Auth.Sessions;

/// <summary>
/// SIG1 (8 Dec 2026): who gets the "New sign-in to your TattooOS account" email, and when. A device is what the
/// Signed-in devices list already shows for a session (PB3): its browser and system label, for example "Chrome on
/// Windows". No second notion of a device, no location lookup.
/// </summary>
public static class NewSignInEmail
{
    public const string Subject = "New sign-in to your TattooOS account";

    /// <summary>The times in the email are Tirana time, with the zone named next to them.</summary>
    public const string TimeZoneId = "Europe/Tirane";

    /// <summary>Where the email sends the reader: the Signed-in devices page (PB3), relative to the app's base URL.</summary>
    public const string DevicesPath = "/account/devices";

    /// <summary>Owners and platform admins only. An owner who also has an artist profile is still in the owner role;
    /// an artist or client account gets nothing.</summary>
    public static bool RoleGetsEmail(IEnumerable<string> roles) =>
        roles.Any(r => string.Equals(r, "owner", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(r, "admin", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Decides for one new session from the account's session rows (this one included). Only rows that started before
    /// this one count, so of two quick sign-ins on the same new device only the first is new. No earlier row at all is
    /// the account's first sign-in (after registration): no email. An earlier row with the same device label is a
    /// device the account already used, live or ended (ended rows are kept 30 days): no email.
    /// </summary>
    public static NewSignInEmailOutcome Decide(SessionSeen current, IEnumerable<SessionSeen> sessionsOfTheAccount)
    {
        List<SessionSeen> earlier = sessionsOfTheAccount
            .Where(s => s.Id != current.Id && StartedBefore(s, current))
            .ToList();
        if (earlier.Count == 0) return NewSignInEmailOutcome.FirstSignIn;
        return earlier.Any(s => string.Equals(s.DeviceLabel, current.DeviceLabel, StringComparison.Ordinal))
            ? NewSignInEmailOutcome.KnownDevice
            : NewSignInEmailOutcome.Sent;
    }

    // Two sessions started in the same microsecond are ordered by id, so exactly one of them is the earlier one.
    private static bool StartedBefore(SessionSeen a, SessionSeen b) =>
        a.CreatedAt < b.CreatedAt || (a.CreatedAt == b.CreatedAt && a.Id.CompareTo(b.Id) < 0);

    /// <summary>"Tuesday, 8 December 2026 at 23:15 (Europe/Tirane)" for a UTC instant.</summary>
    public static string TiranaTime(DateTime utc)
    {
        DateTime local = TimezoneUtils.ToStudioLocal(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeZoneId);
        return $"{local.ToString("dddd, d MMMM yyyy 'at' HH:mm", CultureInfo.InvariantCulture)} ({TimeZoneId})";
    }
}

/// <summary>The part of a session row the decision needs.</summary>
public sealed record SessionSeen(Guid Id, DateTime CreatedAt, string DeviceLabel);

public enum NewSignInEmailOutcome
{
    Sent,
    SessionNotFound,
    RoleNotAlerted,
    FirstSignIn,
    KnownDevice,
    NoEmailAddress,
}

/// <summary>
/// Sends the new sign-in email for one session, if it is due. Only server code sends this (NewSignInEmailJob, queued
/// by a password or Google/Apple sign-in); never a token renewal. Takes the session id only: the job's stored arguments
/// hold no address and no device text.
/// </summary>
public record SendNewSignInEmailCommand(Guid SessionId) : IRequest<NewSignInEmailOutcome>;

public class SendNewSignInEmailValidator : AbstractValidator<SendNewSignInEmailCommand>
{
    public SendNewSignInEmailValidator()
    {
        RuleFor(x => x.SessionId).NotEmpty();
    }
}

public class SendNewSignInEmailHandler(
    IAppDbContext db,
    IIdentityService identity,
    IEmailRenderer emailRenderer,
    INotificationService notifications,
    IAppSettings appSettings,
    ILogger<SendNewSignInEmailHandler> logger)
    : IRequestHandler<SendNewSignInEmailCommand, NewSignInEmailOutcome>
{
    public async Task<NewSignInEmailOutcome> Handle(SendNewSignInEmailCommand command, CancellationToken ct)
    {
        // Sessions belong to an account, not a studio: no tenant query filter applies (UserSessionConfiguration).
        var row = await db.UserSessions.AsNoTracking()
            .Where(s => s.Id == command.SessionId)
            .Select(s => new { s.UserId, s.CreatedAt, s.DeviceLabel })
            .FirstOrDefaultAsync(ct);
        if (row is null) return Skipped(NewSignInEmailOutcome.SessionNotFound, command.SessionId, null);

        // Re-checked here, not trusted from the queueing side: the role may have changed since.
        IReadOnlyList<string> roles = await identity.GetUserRolesAsync(row.UserId, ct);
        if (!NewSignInEmail.RoleGetsEmail(roles))
            return Skipped(NewSignInEmailOutcome.RoleNotAlerted, command.SessionId, row.UserId);

        List<SessionSeen> sessions = await db.UserSessions.AsNoTracking()
            .Where(s => s.UserId == row.UserId)
            .Select(s => new SessionSeen(s.Id, s.CreatedAt, s.DeviceLabel))
            .ToListAsync(ct);
        SessionSeen current = new(command.SessionId, row.CreatedAt, row.DeviceLabel);
        NewSignInEmailOutcome decision = NewSignInEmail.Decide(current, sessions);
        if (decision != NewSignInEmailOutcome.Sent) return Skipped(decision, command.SessionId, row.UserId);

        string? email = await identity.GetUserEmailAsync(row.UserId, ct);
        if (string.IsNullOrWhiteSpace(email))
            return Skipped(NewSignInEmailOutcome.NoEmailAddress, command.SessionId, row.UserId);

        string body = emailRenderer.RenderNewSignIn(
            NewSignInEmail.TiranaTime(row.CreatedAt),
            row.DeviceLabel,
            $"{appSettings.BaseUrl}{NewSignInEmail.DevicesPath}");

        try
        {
            await notifications.SendEmailAsync(email, NewSignInEmail.Subject, body, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Ids only: never the address or the device text. Thrown on so Hangfire tries again; the sign-in itself
            // finished long ago and is not affected.
            logger.LogWarning(
                "New sign-in email for session {SessionId} of user {UserId} could not be sent ({ErrorType})",
                command.SessionId, row.UserId, ex.GetType().Name);
            throw;
        }

        logger.LogInformation("New sign-in email sent for session {SessionId} of user {UserId}", command.SessionId, row.UserId);
        return NewSignInEmailOutcome.Sent;
    }

    private NewSignInEmailOutcome Skipped(NewSignInEmailOutcome outcome, Guid sessionId, Guid? userId)
    {
        logger.LogInformation("New sign-in email not sent for session {SessionId} of user {UserId}: {Outcome}",
            sessionId, userId, outcome);
        return outcome;
    }
}
