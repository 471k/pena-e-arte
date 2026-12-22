namespace Pena_e_Arte.Contracts.Responses;

/// <param name="Snippet">Up to 160 characters of the message around the match.</param>
public record MessageSearchResultResponse(Guid ConversationId, Guid MessageId, DateTime CreatedAt, bool FromMe, string Snippet);
