namespace Pena_e_Arte.Contracts.Responses;

/// <param name="CanEdit">Whether the caller may change or delete it: their own, or any for the owner.</param>
public record SavedReplyResponse(Guid Id, string Title, string Body, bool CanEdit);
