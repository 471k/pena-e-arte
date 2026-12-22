namespace Pena_e_Arte.Contracts.Requests;

/// <summary>PUT /studios/me/public-page: the whole group is saved together, so an empty or missing value clears that
/// setting.</summary>
public record UpdateStudioPublicPageRequest(string? Description, string? CoverImageUrl, string? LogoUrl);
