using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Domain.Entities;

public class FeedbackReport
{
    /// <summary>The studio's name on a request from someone who belongs to none.</summary>
    public const string NoStudioName = "TattooOS";
    public const string GuestRole = "guest";
    public const int MaxTitleLength = 150;
    public const int MaxGuestEmailLength = 254;

    private FeedbackReport() { }

    public Guid Id { get; private set; } = Guid.NewGuid();

    /// <summary>Null for a visitor, and for a client who belongs to no studio.</summary>
    public Guid? StudioId { get; private set; }

    /// <summary>Null for a visitor, who left <see cref="GuestEmail"/> instead.</summary>
    public Guid? SubmitterUserId { get; private set; }
    public string SubmitterRole { get; private set; } = string.Empty;
    public string StudioName { get; private set; } = string.Empty;
    public FeedbackType Type { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string Body { get; private set; } = string.Empty;
    public FeedbackStatus Status { get; private set; } = FeedbackStatus.Open;
    public string? AdminNote { get; private set; }
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;
    public DateTime? ResolvedAt { get; private set; }

    // Optional screenshots/short video clips uploaded via the same R2 presign flow
    // used elsewhere (Design revisions, appointment reference images).
    public List<string> AttachmentUrls { get; private set; } = [];

    /// <summary>How many pictures there were before they were deleted on time (RetentionOptions.SupportRequestPictures). Without
    /// it a request whose text says "see the picture" looks as if nobody had sent one.</summary>
    public int RemovedPictureCount { get; private set; }

    public ICollection<FeedbackMessage> Messages { get; private set; } = [];

    /// <summary>Each time an admin read the chat it came from.</summary>
    public ICollection<SupportAdminAccessLog> ChatReads { get; private set; } = [];

    /// <summary>Where a visitor gets the answer. Personal: never logged, and only the admin sees it.</summary>
    public string? GuestEmail { get; private set; }
    public SupportCategory Category { get; private set; } = SupportCategory.Other;

    /// <summary>Who reads it: decided once, on the server (SupportRequestRouting).</summary>
    public SupportRoute RoutedTo { get; private set; } = SupportRoute.PlatformAdmin;

    /// <summary>The person said it is about the studio's owner, so the owner never gets it.</summary>
    public bool AboutStudioOwner { get; private set; }

    /// <summary>The admin who takes care of it.</summary>
    public Guid? AssignedToUserId { get; private set; }

    /// <summary>The chat it came from. That chat goes after seven days and the request stays, so this can lead to nothing.</summary>
    public Guid? SupportConversationId { get; private set; }
    public SupportSource Source { get; private set; } = SupportSource.Form;

    /// <summary>When the requester last had the answers in front of them. A newer one lights the dot on the help button.</summary>
    public DateTime? RequesterReadAt { get; private set; }

    /// <summary>When its reader (the TattooOS team, or the studio's owner) was last emailed about this support request: about
    /// the request itself, then about the requester's replies. Spaces those emails (SupportReplyEmailJob). Null: never.</summary>
    public DateTime? SupportEmailedAt { get; private set; }

    /// <summary>When the requester was last emailed about a reply. Null: never.</summary>
    public DateTime? RequesterEmailedAt { get; private set; }

    /// <summary>Notes the email about the new request, or takes the note back (null) when it could not be sent.</summary>
    public void SetSupportEmailedAt(DateTime? at) => SupportEmailedAt = at;

    public static FeedbackReport Create(
        Guid studioId,
        Guid submitterUserId,
        string submitterRole,
        string studioName,
        FeedbackType type,
        string title,
        string body,
        IReadOnlyList<string>? attachmentUrls = null)
    {
        return new FeedbackReport
        {
            StudioId = studioId,
            SubmitterUserId = submitterUserId,
            SubmitterRole = submitterRole,
            StudioName = studioName,
            Type = type,
            Title = title.Trim(),
            Body = body.Trim(),
            AttachmentUrls = attachmentUrls?.ToList() ?? [],
        };
    }

    /// <summary>A support request from a signed-in person, with or without a chat before it.</summary>
    public static FeedbackReport CreateFromAssistant(
        Guid submitterUserId,
        string submitterRole,
        Guid? studioId,
        string? studioName,
        string body,
        SupportCategory category,
        SupportRoute routedTo,
        bool aboutStudioOwner,
        Guid? conversationId,
        IReadOnlyList<string>? attachmentUrls = null) =>
        new()
        {
            StudioId = studioId,
            SubmitterUserId = submitterUserId,
            SubmitterRole = submitterRole,
            StudioName = studioName ?? NoStudioName,
            Type = FeedbackType.SupportRequest,
            Title = TitleOf(body),
            Body = body.Trim(),
            Category = category,
            RoutedTo = routedTo,
            AboutStudioOwner = aboutStudioOwner,
            SupportConversationId = conversationId,
            Source = conversationId is null ? SupportSource.Form : SupportSource.Assistant,
            AttachmentUrls = attachmentUrls?.ToList() ?? [],
        };

    /// <summary>A support request from a visitor. It always goes to the TattooOS team.</summary>
    public static FeedbackReport CreateFromGuest(string email, string body, Guid? conversationId, IReadOnlyList<string>? attachmentUrls = null) =>
        new()
        {
            SubmitterRole = GuestRole,
            StudioName = NoStudioName,
            Type = FeedbackType.SupportRequest,
            Title = TitleOf(body),
            Body = body.Trim(),
            GuestEmail = email.Trim(),
            SupportConversationId = conversationId,
            Source = SupportSource.Guest,
            AttachmentUrls = attachmentUrls?.ToList() ?? [],
        };

    /// <summary>The first line of the text, cut where it gets too long.</summary>
    private static string TitleOf(string body)
    {
        string line = body.Trim().Split('\n')[0].Trim();
        if (line.Length <= MaxTitleLength) return line;
        // Never half of a character that takes two places, such as an emoji.
        int end = MaxTitleLength - 1;
        if (char.IsHighSurrogate(line[end - 1])) end--;
        return line[..end].TrimEnd() + "…";
    }

    /// <summary>Notes that the requester has the answers in front of them. Never goes back.</summary>
    public void MarkReadByRequester(DateTime at)
    {
        if (RequesterReadAt is null || RequesterReadAt < at) RequesterReadAt = at;
    }

    /// <param name="adminUserId">The admin who takes care of it; null for nobody.</param>
    public void AssignTo(Guid? adminUserId) => AssignedToUserId = adminUserId;

    public void UpdateStatus(FeedbackStatus status, string? adminNote)
    {
        Status = status;
        AdminNote = adminNote?.Trim();
        ResolvedAt = status is FeedbackStatus.Resolved or FeedbackStatus.Dismissed
            ? DateTime.UtcNow
            : null;
    }

    /// <summary>The admin opens every request; the person who sent it, theirs; a studio's owner, those sent to that studio.
    /// Someone's own request stays inside the studio they are in now. One without a studio is theirs everywhere, and a person
    /// who is in no studio right now (<paramref name="studioId"/> empty) sees all of theirs.</summary>
    public bool IsAccessibleBy(Guid userId, Guid studioId, string role) =>
        string.Equals(role, "admin", StringComparison.OrdinalIgnoreCase)
        || (SubmitterUserId == userId && (StudioId is null || studioId == Guid.Empty || StudioId == studioId))
        || (RoutedTo == SupportRoute.StudioOwner && StudioId is not null && StudioId == studioId
            && string.Equals(role, "owner", StringComparison.OrdinalIgnoreCase));

    /// <summary>The same file under a new reference (the move to private storage). No other change.</summary>
    public void ReplaceAttachment(string current, string replacement) =>
        AttachmentUrls = AttachmentUrls.Select(u => u == current ? replacement : u).ToList();

    /// <summary>Its pictures are deleted; the text stays. Call it once the files are gone.</summary>
    public void ForgetPictures()
    {
        RemovedPictureCount += AttachmentUrls.Count;
        AttachmentUrls = [];
    }
}
