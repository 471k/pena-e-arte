namespace Pena_e_Arte.Contracts.Responses;

/// <summary>For the studio's team only, never part of anything a client can ask for.</summary>
public record ClientNoteResponse(
    Guid Id, string AuthorName, string Body, DateTime CreatedAt, DateTime? EditedAt, bool CanEdit, bool CanDelete);
