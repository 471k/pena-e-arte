namespace Pena_e_Arte.Domain.Exceptions;

/// <summary>
/// The request has a shape only a browser tab still running an older build of the app sends, and it can no longer
/// be served: the person has to reload the page to get the current app. Mapped to 422 with code
/// CLIENT_RELOAD_REQUIRED, so the app can show its "TattooOS has been updated" bar without matching on the message
/// text (REL1, 8 Dec 2026). It is a <see cref="BusinessRuleViolationException"/>, so the status and the sentence
/// the person sees are what they were before the code existed.
/// <para>Use it only for that case. A new request field still starts optional: an open tab keeps running the old
/// app until the person reloads, and the bar only asks them to.</para>
/// </summary>
public sealed class ClientReloadRequiredException(string message) : BusinessRuleViolationException(message);
