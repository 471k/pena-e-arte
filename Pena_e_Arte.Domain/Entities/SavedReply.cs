namespace Pena_e_Arte.Domain.Entities;

/// <summary>Text the studio's team keeps for messages it writes often. Shared by the whole studio; clients never see the list.</summary>
public class SavedReply : TenantEntity
{
    public const int MaxTitleLength = 80;
    public const int MaxBodyLength = 2000;
    public const int MaxPerStudio = 50;

    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;

    /// <summary>An artist may change their own; the owner may change all.</summary>
    public Guid CreatedByUserId { get; set; }
}
