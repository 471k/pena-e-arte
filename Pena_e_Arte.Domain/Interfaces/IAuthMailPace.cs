namespace Pena_e_Arte.Domain.Interfaces;

/// <summary>The account emails that anyone can ask for by pressing a button.</summary>
public static class AuthMailKinds
{
    public const string PasswordReset = "password-reset";
    public const string ConfirmEmail = "confirm-email";
    public const string ChangeEmail = "change-email";
}

/// <summary>
/// How often one kind of account email goes to one address: once a minute and five times an hour. Kept in Redis; when it
/// can't be read, the email goes out.
/// </summary>
public interface IAuthMailPace
{
    /// <summary>Zero: send it, and it is counted. Otherwise how long until the next one may go out.</summary>
    Task<TimeSpan> TryTakeAsync(string kind, string recipient, CancellationToken ct);

    /// <summary>The email that was counted could not be sent, so the next one needn't wait for it. Never throws.</summary>
    Task GiveBackAsync(string kind, string recipient, CancellationToken ct);
}
