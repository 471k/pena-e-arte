namespace Pena_e_Arte.Domain.Exceptions;

/// <summary>
/// Refused for now: the API answers 429 with <see cref="ErrorCode"/>, the wait in seconds in the body and in
/// <c>Retry-After</c>. The message says the wait in words. Never put an email in it.
/// </summary>
public abstract class TryAgainLaterException(string message, string errorCode, TimeSpan wait) : DomainException(message)
{
    public string ErrorCode { get; } = errorCode;

    public int RetryAfterSeconds { get; } = Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds));

    /// <summary>"half a minute", "a minute", "8 minutes": rounded up, so that a try after that time isn't too soon.</summary>
    protected static string InWords(TimeSpan wait) => wait.TotalSeconds switch
    {
        <= 30 => "half a minute",
        <= 60 => "a minute",
        _ => $"{(int)Math.Ceiling(wait.TotalMinutes)} minutes",
    };
}

/// <summary>Too many wrong passwords for this email. The same whether or not anybody has it.</summary>
// TODO(marketing): the sentence. The sign-in page turns "reset your password" into a link.
public sealed class SignInTooSoonException(TimeSpan wait) : TryAgainLaterException(
    $"Too many wrong tries. Wait {InWords(wait)}, then try again, or reset your password.", Code, wait)
{
    public const string Code = "SIGN_IN_TOO_SOON";
}

/// <summary>Too many wrong codes for this account's second step.</summary>
// TODO(marketing): the sentence.
public sealed class CodeTooSoonException(TimeSpan wait) : TryAgainLaterException(
    $"Too many wrong codes. Wait {InWords(wait)}, then try again.", Code, wait)
{
    public const string Code = "CODE_TOO_SOON";
}

/// <summary>The same email went to this address a moment ago.</summary>
// TODO(marketing): the sentence.
public sealed class MailJustSentException(TimeSpan wait) : TryAgainLaterException(
    $"We sent it a moment ago. Check your inbox and spam, then try again in {InWords(wait)}.", Code, wait)
{
    public const string Code = "MAIL_JUST_SENT";
}
