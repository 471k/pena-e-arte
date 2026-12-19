namespace Pena_e_Arte.Contracts.Responses.Public;

/// <summary>
/// One page of the public portfolio feed. The endpoint sends <see cref="Items"/> as the JSON body and
/// <see cref="Total"/> in the X-Total-Count header, so the body stays the array it always was.
/// </summary>
/// <param name="Items">The page's images, in the order asked for.</param>
/// <param name="Total">Every image the same filters match, on all pages.</param>
public record PortfolioFeedPage(List<PortfolioImageResponse> Items, int Total);
