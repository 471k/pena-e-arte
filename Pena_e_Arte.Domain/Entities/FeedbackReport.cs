using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Domain.Entities;

public class FeedbackReport
{
    private FeedbackReport() { }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid StudioId { get; private set; }
    public Guid SubmitterUserId { get; private set; }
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

    public ICollection<FeedbackMessage> Messages { get; private set; } = [];

    /// <summary>When the TattooOS team was last emailed about this support request: about the request itself, then about
    /// the requester's replies. Spaces those emails (SupportReplyEmailJob). Null: never.</summary>
    public DateTime? SupportEmailedAt { get; private set; }

    /// <summary>When the requester was last emailed about a reply from the TattooOS team. Null: never.</summary>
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

    public void UpdateStatus(FeedbackStatus status, string? adminNote)
    {
        Status = status;
        AdminNote = adminNote?.Trim();
        ResolvedAt = status is FeedbackStatus.Resolved or FeedbackStatus.Dismissed
            ? DateTime.UtcNow
            : null;
    }

    /// <summary>Admin can access any ticket; everyone else only their own, within their own studio.</summary>
    public bool IsAccessibleBy(Guid userId, Guid studioId, string role) =>
        string.Equals(role, "admin", StringComparison.OrdinalIgnoreCase)
        || (SubmitterUserId == userId && StudioId == studioId);

    /// <summary>The same file under a new reference (the move to private storage). No other change.</summary>
    public void ReplaceAttachment(string current, string replacement) =>
        AttachmentUrls = AttachmentUrls.Select(u => u == current ? replacement : u).ToList();
}
