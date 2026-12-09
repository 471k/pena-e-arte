namespace Pena_e_Arte.Domain.Exceptions;

/// <summary>OPT2: a preference or unsubscribe link whose signature does not verify (tampered, cut short, made up).
/// 400. The message never repeats anything from the token.</summary>
public class PreferenceLinkInvalidException()
    : DomainException("This link isn't valid. Open it straight from the email.");

/// <summary>OPT2: a correctly signed preference link past its 90 days, used to save. 410. Reading an expired link is
/// not an error: the page gets the studio's name and nothing else.</summary>
public class PreferenceLinkExpiredException()
    : DomainException("This link has expired. Use the link in a newer email from the studio.");
