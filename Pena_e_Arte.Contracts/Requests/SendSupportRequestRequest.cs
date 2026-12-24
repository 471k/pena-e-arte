namespace Pena_e_Arte.Contracts.Requests;

/// <param name="Text">10 to 2,000 characters.</param>
/// <param name="Category">"Studio", "Platform", "Account" or "Other".</param>
/// <param name="Reader">Who the person picked: "StudioOwner" or "PlatformAdmin". The server decides, and says who got it.</param>
/// <param name="StudioId">Only from someone who is in no studio right now: which of theirs they mean.</param>
/// <param name="ConversationId">The chat with the assistant it comes from.</param>
/// <param name="ScreenshotIds">At most 3 pictures, uploaded before. The request keeps copies of its own.</param>
public record SendSupportRequestRequest(
    string Text, string Category, string Reader, bool AboutStudioOwner = false, Guid? StudioId = null, Guid? ConversationId = null,
    IReadOnlyList<Guid>? ScreenshotIds = null);

/// <param name="Consent">"We'll use this email only to answer this request" is ticked.</param>
public record SendGuestSupportRequestRequest(
    string Text, string Email, bool Consent, Guid? ConversationId = null, IReadOnlyList<Guid>? ScreenshotIds = null);
