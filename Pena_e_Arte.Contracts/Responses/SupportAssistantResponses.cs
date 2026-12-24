namespace Pena_e_Arte.Contracts.Responses;

/// <param name="AssistantEnabled">Switched on, with a key, and under the month's ceiling. Off is an answer, not an error.</param>
/// <param name="GuestRequestsEnabled">Whether a visitor can send a request to a person from the window.</param>
public record SupportConfigResponse(bool AssistantEnabled, bool ScreenshotsEnabled, bool GuestRequestsEnabled);

/// <param name="SessionToken">A visitor's token, sent back in the <c>X-Support-Session</c> header. Null for a signed-in person.</param>
/// <param name="Greeting">The assistant's first message.</param>
public record SupportConversationResponse(Guid Id, string? SessionToken, string Greeting);

/// <summary>Where the browser uploads a picture to (PUT), and the id it is sent with.</summary>
/// <param name="SessionToken">A visitor's token, like a chat's. Null for a signed-in person.</param>
public record SupportScreenshotUploadResponse(Guid Id, string UploadUrl, string? SessionToken);

/// <summary>A piece of text. <paramref name="Link"/> is a page of the app or an https address, checked on the server.</summary>
public record SupportSpan(string Text, bool Bold, string? Link);

/// <param name="Kind">"paragraph" (one item), "bullets" or "steps" (a numbered list).</param>
public record SupportBlock(string Kind, IReadOnlyList<IReadOnlyList<SupportSpan>> Items);

/// <summary>An article an answer came from.</summary>
public record SupportSourceResponse(string ArticleId, string Title);

/// <param name="Outcome">"answered", "no-answer", "escalated", "quota-blocked" or "fixed-reply".</param>
/// <param name="Reply">The name of the fixed reply, for example "noAnswer" or "error"; null for an answer from the articles.</param>
/// <param name="Handoff">Offer to pass the question to a person.</param>
/// <param name="TeamOnly">A request about this goes to the TattooOS team, never to the studio.</param>
/// <param name="OffersStudio">The reply asks whether to let the studio know, so a request about it starts with the studio picked.</param>
public record SupportMessageResponse(
    Guid Id,
    string Outcome,
    string? Reply,
    IReadOnlyList<SupportBlock> Blocks,
    IReadOnlyList<SupportSourceResponse> Sources,
    string? SuggestedRoute,
    string? SuggestedTarget,
    bool Handoff,
    bool TeamOnly,
    bool OffersStudio,
    DateTime CreatedAt);
