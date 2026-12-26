namespace Pena_e_Arte.Contracts.Responses;

/// <summary>
/// A feedback report as its submitter sees it (GET /api/v1/feedback/mine and the POST /api/v1/feedback
/// response). Deliberately has no AdminNote: that field is the platform admin's internal note
/// (Help: "only visible to you, not the sender"), so it must not be in this type at all rather than
/// being nulled out. The admin inbox uses <see cref="FeedbackReportResponse"/>, which keeps it.
/// </summary>
/// <param name="RoutedTo">Who reads it: "PlatformAdmin" (the TattooOS team) or "StudioOwner".</param>
/// <param name="HasNewAnswer">Someone answered since the submitter last opened it. Always false in the POST response.</param>
/// <param name="ChatReadAt">When a TattooOS admin read the chat it came from. Why is the admin's to know, not here.</param>
/// <param name="RemovedPictureCount">Pictures that came with it and are deleted by now.</param>
public record MyFeedbackReportResponse(
    Guid Id,
    string Type,
    string Title,
    string Body,
    string Status,
    string StudioName,
    string SubmitterRole,
    DateTime CreatedAt,
    DateTime? ResolvedAt,
    string RoutedTo,
    bool HasNewAnswer,
    IReadOnlyList<DateTime> ChatReadAt,
    IReadOnlyList<string>? AttachmentUrls = null,
    int RemovedPictureCount = 0);
