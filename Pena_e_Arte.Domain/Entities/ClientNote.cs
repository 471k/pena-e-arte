namespace Pena_e_Arte.Domain.Entities;

/// <summary>
/// What the studio's team writes down about a client for each other (MESSAGES-REST P4). The owner and the client's own
/// artists read it (<c>ArtistClientAccess</c>); the client never does: no answer that a client can call, no export, event,
/// email or external API may carry it. Health details belong in <see cref="ClientProfile"/>, not here.
/// </summary>
public class ClientNote : TenantEntity
{
    public const int MaxBodyLength = 2000;

    public Guid ClientId { get; set; }
    public Client Client { get; set; } = null!;
    public Guid AuthorUserId { get; set; }

    /// <summary>"owner" or "artist" when it was written: where to look for the author's name.</summary>
    public string AuthorRole { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public DateTime? EditedAt { get; set; }
}
