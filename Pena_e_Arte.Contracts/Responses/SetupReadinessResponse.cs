namespace Pena_e_Arte.Contracts.Responses;

/// <summary>
/// The owner's setup checklist (E05a, O02; PayModel added by A07a, Services by C04, BookingPage by OWNER-DASHBOARD,
/// PortfolioPhotos, CoverPhoto, Description and Logo by STUDIO-PAGE, Contact by STUDIO-ARTIST-BOOK), one entry per area
/// in a fixed order: Artists, Services, PortfolioPhotos, CoverPhoto, Description, Logo, BookingPage, DepositRules,
/// Hours, PayModel, Contact. The page has its own order. A client skips an area it doesn't know.
/// </summary>
public record SetupReadinessResponse(IReadOnlyList<SetupAreaResponse> Areas);

/// <param name="Area">"Artists", "Services", "PortfolioPhotos", "CoverPhoto", "Description", "Logo", "BookingPage",
/// "DepositRules", "Hours", "PayModel" or "Contact".</param>
/// <param name="State">"NotConfigured", "DefaultUnreviewed" or "Reviewed".</param>
/// <param name="ReviewedAt">When the owner confirmed it, for areas that record that (Hours, PayModel; BookingPage:
/// when it was first shared). Null otherwise.</param>
/// <param name="Detail">What is missing, where "not configured" can mean two things: "NoWorkingHours" on Artists when
/// the studio has an artist but nobody has a working day. Null otherwise.</param>
public record SetupAreaResponse(string Area, string State, DateTime? ReviewedAt, string? Detail = null);
