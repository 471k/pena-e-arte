namespace Pena_e_Arte.Contracts.Requests;

/// <summary>A new saved reply, or the new title and text of one.</summary>
public record SaveReplyRequest(string Title, string Body);
