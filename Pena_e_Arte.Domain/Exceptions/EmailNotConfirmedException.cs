namespace Pena_e_Arte.Domain.Exceptions;

/// <summary>
/// A signed-in person asks for something that needs a confirmed email: the record a studio keeps under that address, or
/// a request to join a studio sent to it. The API answers 422 with the code <c>EMAIL_NOT_CONFIRMED</c>, so the page can
/// offer to send the link again. Never put the email in the message.
/// </summary>
// TODO(marketing): the sentence.
public sealed class EmailNotConfirmedException()
    : BusinessRuleViolationException("Confirm your email first. We sent a link to it.")
{
    public const string Code = "EMAIL_NOT_CONFIRMED";
}
