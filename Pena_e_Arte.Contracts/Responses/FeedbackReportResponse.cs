namespace Pena_e_Arte.Contracts.Responses;

/// <summary>A report or request as the admin sees it.</summary>
/// <param name="GuestEmail">Where a visitor's answer goes; null for everyone who has an account.</param>
/// <param name="Source">"Form", "Assistant" (from a chat) or "Guest" (a visitor).</param>
/// <param name="RoutedTo">Who reads it: "PlatformAdmin" or "StudioOwner".</param>
/// <param name="AssignedToUserId">The admin who takes care of it.</param>
/// <param name="HasChat">The chat it came from still exists (seven days).</param>
/// <param name="ChatReadAt">When an admin read that chat's text.</param>
/// <param name="RemovedPictureCount">Pictures that came with it and are deleted by now.</param>
public record FeedbackReportResponse(
    Guid Id,
    string Type,
    string Title,
    string Body,
    string Status,
    string StudioName,
    string SubmitterRole,
    string? AdminNote,
    DateTime CreatedAt,
    DateTime? ResolvedAt,
    IReadOnlyList<string>? AttachmentUrls,
    string? GuestEmail,
    string Category,
    string Source,
    string RoutedTo,
    bool AboutStudioOwner,
    Guid? AssignedToUserId,
    bool HasChat,
    IReadOnlyList<DateTime> ChatReadAt,
    int RemovedPictureCount);
