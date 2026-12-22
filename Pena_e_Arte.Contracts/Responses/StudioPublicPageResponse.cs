namespace Pena_e_Arte.Contracts.Responses;

/// <summary>What the owner sets for the studio's public page, /s/{slug} (Studio Settings, "Public page").</summary>
public record StudioPublicPageResponse(string Slug, string? Description, string? CoverImageUrl, string? LogoUrl);
