using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Application.Notifications;

/// <summary>
/// W3 (D7): the one place that decides whether a studio may send another SMS this month, and what happens when it may
/// not. Every path that texts a client asks <see cref="CanSendAsync"/> first (the eight paths in architecture.md,
/// "W3 SMS allowance"); none decides on its own.
/// <para>Allowance: the studio's plan's <c>MaxSmsPerMonth</c> (null = unlimited; no plan yet, a trial = <c>TrialPolicy.SmsDuringTrial</c>, F5),
/// counted on NotificationLog rows with Channel Sms and IsSuccess true since the UTC month start (R2: only sent
/// messages cost money). Counts messages, not provider segments (R4). Two simultaneous sends can overshoot by a
/// message or two (R9, the same accepted race as PlanLimitService).</para>
/// <para>Never throws into the caller's action: a used-up allowance means email instead, or nothing, never an error (R3).</para>
/// </summary>
public interface ISmsAllowance
{
    /// <summary>True when the studio may send one more SMS in its allowance period (this calendar month on a plan; the
    /// whole trial without one, RUN8 Phase 9). If the check itself fails (the database is unreachable), true: the
    /// message goes as it did before W3 rather than not at all (R3).</summary>
    Task<bool> CanSendAsync(Guid studioId, CancellationToken ct = default);

    /// <summary>SMS sent (IsSuccess) by the studio in its allowance period: since the UTC month start on a plan, since
    /// the trial started without one (RUN8 Phase 9). Cached briefly.</summary>
    Task<int> CountSentInPeriodAsync(Guid studioId, CancellationToken ct = default);

    /// <summary>Call after writing an SMS NotificationLog row, so the next check sees it (write-through).</summary>
    Task InvalidateSmsUsageAsync(Guid studioId, CancellationToken ct = default);

    /// <summary>R3, when <see cref="CanSendAsync"/> said no: skip (the event already emailed the client), send the
    /// email instead (logged as an Email row whose subject ends with <see cref="FallbackSubjectSuffix"/>), or, with no
    /// email address, send nothing and log a warning. Writes and saves its own log row; never throws.</summary>
    Task<SmsFallbackResult> FallBackAsync(SmsFallback fallback, CancellationToken ct = default);

    /// <summary>Appended to the subject of an email sent in place of an SMS, so the studio's notification list says why.</summary>
    public const string FallbackSubjectSuffix = " (SMS allowance used)";
}

/// <summary>One SMS that the allowance stopped. <paramref name="Path"/> names the sending path for the log line (no
/// PII); <paramref name="AlreadyEmailed"/> is true when the same event already emailed the client;
/// <paramref name="Email"/>, <paramref name="Subject"/> and <paramref name="Body"/> are the email to send instead.</summary>
public sealed record SmsFallback(
    Guid StudioId,
    string Path,
    bool AlreadyEmailed,
    string? Email,
    string Subject,
    string Body,
    Guid? RecipientId,
    NotificationRecipientType RecipientType,
    Guid? AppointmentId = null);

public enum SmsFallbackOutcome
{
    /// <summary>The event already emailed the client; the SMS is simply not sent (no log row).</summary>
    SkippedAlreadyEmailed,
    /// <summary>The email went out in place of the SMS.</summary>
    SentByEmail,
    /// <summary>The email in place of the SMS was attempted and failed at the provider (logged, IsSuccess false).</summary>
    EmailFailed,
    /// <summary>No email address to fall back to: nothing was sent.</summary>
    NothingSent,
}

/// <summary><paramref name="Log"/> is the Email row written for <see cref="SmsFallbackOutcome.SentByEmail"/> or
/// <see cref="SmsFallbackOutcome.EmailFailed"/>, for the caller's realtime notice; null otherwise.</summary>
public sealed record SmsFallbackResult(SmsFallbackOutcome Outcome, NotificationLog? Log);

public static class SmsAllowanceExtensions
{
    /// <summary>The last condition of a path's "send the SMS" if: true when the SMS may go; otherwise runs
    /// <see cref="ISmsAllowance.FallBackAsync"/> (skip or email instead) and returns false.</summary>
    public static async Task<bool> CheckOrFallBackAsync(
        this ISmsAllowance allowance, SmsFallback fallback, CancellationToken ct = default)
    {
        if (await allowance.CanSendAsync(fallback.StudioId, ct)) return true;
        await allowance.FallBackAsync(fallback, ct);
        return false;
    }
}
