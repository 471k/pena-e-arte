using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Domain.Entities;

/// <summary>
/// One person's side of one notice about a legal text (PRIVACY-NOTICE, 24 December 2026): how far their email is, and
/// whether they closed the notice in the app.
///
/// Not tenant-scoped, like <see cref="NotificationSeenMarker"/>: it belongs to the person. Outside the sending job and the
/// admin's counts, every read and write is by the caller's own <see cref="UserId"/>. It holds no email address: the job
/// reads that from the account at the moment it sends.
/// </summary>
public class PolicyNoticeReceipt
{
    public const int NoticeKeyMaxLength = 64;

    /// <summary>How often one person's email is tried in all.</summary>
    public const int MaxAttempts = 3;

    /// <summary>How long a failed or unfinished try rests before the next one.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromHours(1);

    private PolicyNoticeReceipt() { }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public string NoticeKey { get; private set; } = string.Empty;
    public Guid UserId { get; private set; }
    public PolicyNoticeEmailState EmailState { get; private set; }
    public int Attempts { get; private set; }
    public DateTime? LastAttemptAt { get; private set; }
    public DateTime? EmailSentAt { get; private set; }
    public DateTime? DismissedAt { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    public static PolicyNoticeReceipt Create(string noticeKey, Guid userId, bool needsEmail, DateTime now) =>
        new()
        {
            NoticeKey = noticeKey,
            UserId = userId,
            EmailState = needsEmail ? PolicyNoticeEmailState.Pending : PolicyNoticeEmailState.NotNeeded,
            CreatedAt = now,
            UpdatedAt = now,
        };

    /// <summary>Whether the email can be tried now. A try whose end nobody recorded counts like a failed one: for a legal
    /// notice, the same email twice is better than none.</summary>
    public bool IsDue(DateTime now) => EmailState switch
    {
        PolicyNoticeEmailState.Pending => true,
        PolicyNoticeEmailState.Failed or PolicyNoticeEmailState.Sending =>
            Attempts < MaxAttempts && LastAttemptAt <= now - RetryAfter,
        _ => false,
    };

    /// <summary>Every try is used up and the last one is over: nothing sends this email any more by itself.</summary>
    public bool HasGivenUp(DateTime now) =>
        EmailState is PolicyNoticeEmailState.Failed or PolicyNoticeEmailState.Sending
        && Attempts >= MaxAttempts && LastAttemptAt <= now - RetryAfter;

    /// <summary>Gives a used-up email its tries back (NOTICE-SEND-AGAIN). The job sends it. False: there was nothing to do.</summary>
    public bool TryAgain(DateTime now)
    {
        if (!HasGivenUp(now)) return false;
        Attempts = 0;
        Move(PolicyNoticeEmailState.Pending, now);
        return true;
    }

    /// <summary>A closed account needs no email any more; one that was opened again does.</summary>
    public void FollowAccount(bool isOpen, DateTime now)
    {
        if (isOpen && EmailState == PolicyNoticeEmailState.NotNeeded)
            Move(PolicyNoticeEmailState.Pending, now);
        else if (!isOpen && EmailState != PolicyNoticeEmailState.Sent && EmailState != PolicyNoticeEmailState.NotNeeded)
            Move(PolicyNoticeEmailState.NotNeeded, now);
    }

    /// <summary>Saved before the provider is asked, so a run that stops in between leaves a trace.</summary>
    public void StartSending(DateTime now)
    {
        Attempts++;
        LastAttemptAt = now;
        Move(PolicyNoticeEmailState.Sending, now);
    }

    public void MarkSent(DateTime now)
    {
        EmailSentAt = now;
        Move(PolicyNoticeEmailState.Sent, now);
    }

    public void MarkFailed(DateTime now) => Move(PolicyNoticeEmailState.Failed, now);

    /// <summary>The person closed the notice in the app. Closing it twice keeps the first time.</summary>
    public void Dismiss(DateTime now)
    {
        if (DismissedAt is not null) return;
        DismissedAt = now;
        UpdatedAt = now;
    }

    private void Move(PolicyNoticeEmailState state, DateTime now)
    {
        EmailState = state;
        UpdatedAt = now;
    }
}
