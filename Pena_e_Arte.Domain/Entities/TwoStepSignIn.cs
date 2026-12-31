namespace Pena_e_Arte.Domain.Entities;

/// <summary>
/// AUTH-SECOND-STEP: one account's authenticator app. Whether the step is asked for is Identity's
/// <c>TwoFactorEnabled</c>; this row holds what the check needs. Not tenant-scoped, like <see cref="UserSession"/>: it
/// belongs to the account. Deleted with the login.
/// </summary>
public class TwoStepSignIn
{
    private TwoStepSignIn() { }

    /// <summary>The account, and the row's key: there is one for each.</summary>
    public Guid UserId { get; private set; }

    /// <summary>The app's key, encrypted (<see cref="Interfaces.IAppKeyProtector"/>). Null until the first code was right.</summary>
    public string? EncryptedKey { get; private set; }

    /// <summary>A key that was shown but not confirmed with a code yet. The one above goes on working until then.</summary>
    public string? EncryptedPendingKey { get; private set; }

    public DateTime? PendingSince { get; private set; }

    /// <summary>The session that proved who it is before the key was shown. Only that one can confirm it.</summary>
    public Guid? PendingSessionId { get; private set; }

    public DateTime? EnabledAt { get; private set; }

    /// <summary>The 30 seconds the last accepted code belongs to. That code and older ones are refused.</summary>
    public long? LastAcceptedStep { get; private set; }

    public DateTime UpdatedAt { get; private set; }

    public static TwoStepSignIn Create(Guid userId, DateTime now) => new() { UserId = userId, UpdatedAt = now };

    public void Offer(string encryptedKey, Guid? sessionId, DateTime now)
    {
        EncryptedPendingKey = encryptedKey;
        PendingSince = now;
        PendingSessionId = sessionId;
        UpdatedAt = now;
    }

    /// <summary>Whether the shown key can still be confirmed, by this session.</summary>
    public bool CanConfirm(Guid? sessionId, DateTime now) =>
        EncryptedPendingKey is not null && PendingSessionId == sessionId && now < PendingSince + Services.TwoStepRules.SetupLifetime;

    /// <summary>A code of the shown key was right: from now on it is the one that counts.</summary>
    public void Confirm(long acceptedStep, DateTime now)
    {
        EncryptedKey = EncryptedPendingKey ?? throw new InvalidOperationException("No key was offered.");
        EncryptedPendingKey = null;
        PendingSince = null;
        PendingSessionId = null;
        LastAcceptedStep = acceptedStep;
        EnabledAt ??= now;
        UpdatedAt = now;
    }

    /// <summary>Only for the key ring's rotation: the same keys, encrypted anew.</summary>
    public void Reencrypt(string? encryptedKey, string? encryptedPendingKey)
    {
        EncryptedKey = encryptedKey;
        EncryptedPendingKey = encryptedPendingKey;
    }
}
