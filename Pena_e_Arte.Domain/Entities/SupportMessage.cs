namespace Pena_e_Arte.Domain.Entities;

/// <summary>One message of a <see cref="SupportConversation"/>: what the person wrote, or what came back. Its text is
/// never logged and is deleted with the conversation.</summary>
public class SupportMessage
{
    public const string FromPerson = "person";
    public const string FromAssistant = "assistant";
    public const int MaxPersonText = 2000;

    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid ConversationId { get; init; }

    /// <summary>Its place in the conversation, from 1. Two messages can carry the same time.</summary>
    public int Number { get; init; }
    public string Sender { get; init; } = string.Empty;
    public string Text { get; init; } = string.Empty;

    /// <summary>One of <c>SupportOutcomes</c>; null on the person's own messages.</summary>
    public string? Outcome { get; init; }

    /// <summary>The groups of <c>sensitive-topics.json</c> the message matched, the answered one first, separated by commas.
    /// Never logged.</summary>
    public string? SensitiveCategory { get; init; }
    public List<Guid> CitedSectionIds { get; init; } = [];

    /// <summary>The page the person was on, as a pattern (<c>/clients/:id</c>), never the real address.</summary>
    public string? Route { get; init; }
    public string? SuggestedRoute { get; init; }
    public string? SuggestedTarget { get; init; }

    /// <summary>Whether the answer offers to pass the question to a person.</summary>
    public bool Handoff { get; init; }
    public string? PromptVersion { get; init; }
    public int InputTokens { get; init; }
    public int OutputTokens { get; init; }
    public int LatencyMs { get; init; }

    /// <summary>The picture that came with it: the id of its <see cref="SupportScreenshot"/>, never the file's address.</summary>
    public string? ScreenshotKey { get; init; }
    public bool? Helpful { get; set; }
    public DateTime CreatedAt { get; init; }
    public DateTime ExpiresAt { get; init; }
}
