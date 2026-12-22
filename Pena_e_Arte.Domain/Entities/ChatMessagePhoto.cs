namespace Pena_e_Arte.Domain.Entities;

/// <summary>A photo in a message. Kept for a year (RetentionOptions.MessagePhotos); the message itself stays, and its
/// <see cref="ChatMessage.PhotoCount"/> then says that there was one.</summary>
public class ChatMessagePhoto : TenantEntity
{
    public Guid ChatMessageId { get; set; }

    /// <summary>The message's conversation, so that its files are found without going through the messages.</summary>
    public Guid ConversationId { get; set; }

    /// <summary>What storage gave for the file, never an address to open: private, so every read signs it.</summary>
    public string ImageUrl { get; set; } = string.Empty;

    public int Width { get; set; }
    public int Height { get; set; }
    public int Position { get; set; }
}
