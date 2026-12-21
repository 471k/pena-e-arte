namespace Pena_e_Arte.Domain.Exceptions;

/// <summary>
/// OAuth (Google/Apple) sign-in reached the server with a valid token, but no TattooOS account can sign in with that
/// email: none exists, or it is locked out (one answer for both, so a lockout isn't revealed). The API answers 422 with
/// the code <c>OAUTH_NO_ACCOUNT</c>, so the sign-in page can offer "Sign up" and "Start your free trial" without
/// matching English text. The message is the same fixed sentence as before this type existed; never put the email in it.
/// </summary>
public sealed class OAuthAccountNotFoundException(string message) : BusinessRuleViolationException(message)
{
    public const string Code = "OAUTH_NO_ACCOUNT";
}
