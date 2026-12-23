namespace Pena_e_Arte.Contracts.Responses.Public;

public record PublicArtistResponse(
    Guid ArtistId,
    string Name,
    string Slug,
    string? Bio,
    string? ProfileImageUrl,
    IReadOnlyList<ArtistPortfolioImageResponse> PortfolioImages,
    List<string> Specializations,
    decimal? HourlyRate,
    decimal? AverageRating,
    int ReviewCount,
    string StudioName,
    string StudioSlug,
    bool ShowBookingCta,
    bool IsOwnProfile,
    IReadOnlyList<PublicSocialLinkResponse> SocialLinks,
    string Currency,
    // The studio's ISO country code: with Currency it tells the page whether to show lek next to
    // euro prices (Albanian EUR studios only).
    string CountryCode = "",
    // False when the studio's owner took it off Discover: the page then asks search engines not to index it.
    bool ListedOnDiscover = true,
    // Where the studio is and which clock its times are on, for "at {studio}, {city}" and the next open time.
    string StudioCity = "",
    string StudioTimezone = "");
