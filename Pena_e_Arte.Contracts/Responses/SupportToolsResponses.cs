namespace Pena_e_Arte.Contracts.Responses;

/// <summary>A support request as the studio's owner sees it. No AdminNote, and nothing about requests for the TattooOS team.</summary>
/// <param name="SubmitterName">From the studio's own client or artist record; null when there is none any more.</param>
/// <param name="ClientId">The sender's client record in this studio.</param>
/// <param name="ChatReadAt">When a TattooOS admin read the chat it came from.</param>
/// <param name="RemovedPictureCount">Pictures that came with it and are deleted by now.</param>
public record StudioSupportRequestResponse(
    Guid Id,
    string Type,
    string Title,
    string Body,
    string Status,
    string StudioName,
    string SubmitterRole,
    string? SubmitterName,
    Guid? ClientId,
    string Category,
    DateTime CreatedAt,
    DateTime? ResolvedAt,
    IReadOnlyList<DateTime> ChatReadAt,
    IReadOnlyList<string> AttachmentUrls,
    int RemovedPictureCount);

public record StudioSupportRequestPageResponse(List<StudioSupportRequestResponse> Items, int TotalCount, int Page, int PageSize);

/// <summary>Someone a request can be assigned to.</summary>
public record PlatformAdminResponse(Guid Id, string Name);

/// <summary>The figures of the chat behind a request: no text, and not what kind a serious message was.</summary>
/// <param name="DeletedAt">When the chat goes, seven days after it began.</param>
public record SupportChatFiguresResponse(DateTime StartedAt, DateTime DeletedAt, IReadOnlyList<SupportChatAnswerFigures> Answers);

/// <param name="Articles">The titles of the articles the answer came from.</param>
public record SupportChatAnswerFigures(
    DateTime AskedAt, string Outcome, IReadOnlyList<string> Articles, int InputTokens, int OutputTokens, int LatencyMs, bool? Helpful);

public record SupportChatTextResponse(IReadOnlyList<SupportChatLine> Lines);

/// <param name="HasPicture">A picture came with it. The picture itself isn't shown: it reaches a person only when it is sent with a request.</param>
public record SupportChatLine(DateTime At, bool FromPerson, string Text, bool HasPicture);

/// <param name="Days">The period, in UTC days, today included.</param>
/// <param name="ChatsWithRequest">Chats that led to a request to a person.</param>
/// <param name="Answered">Questions answered from the articles.</param>
/// <param name="NoAnswer">Questions the assistant had no answer to, or whose call failed.</param>
/// <param name="Requests">Support requests sent in the period, from a chat or not.</param>
/// <param name="State">"On", "Paused" (the month's ceiling is reached) or "Off", for signed-in people.</param>
public record SupportFiguresResponse(
    int Days,
    IReadOnlyList<SupportFiguresDay> ChatsByDay,
    int Chats,
    int ChatsWithRequest,
    int Answered,
    int NoAnswer,
    int Helpful,
    int NotHelpful,
    int Requests,
    int ModelCalls,
    int FailedCalls,
    decimal CostThisMonthUsd,
    decimal CostAlertUsd,
    decimal CostCeilingUsd,
    string State,
    IReadOnlyList<SupportUnansweredQuestion> Unanswered);

public record SupportFiguresDay(DateOnly Date, int Chats);

/// <param name="Text">The question as it was asked last, with addresses, links and long numbers masked.</param>
public record SupportUnansweredQuestion(string Text, int Count);
