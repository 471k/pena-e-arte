using MediatR;
using Pena_e_Arte.Application.Search;
using Pena_e_Arte.Contracts.Responses;

namespace Pena_e_Arte.API.Endpoints;

public static class SearchEndpoints
{
    public static void MapSearchEndpoints(this IEndpointRouteBuilder app)
    {
        // PB4: the staff quick search. Staff only; what each role finds is decided in the handler.
        app.MapGet("/api/v1/search", QuickSearch)
            .RequireAuthorization("ArtistAndAbove");
    }

    private static async Task<IResult> QuickSearch(
        string? q,
        ISender mediator,
        CancellationToken ct)
    {
        QuickSearchResponse result = await mediator.Send(new QuickSearchQuery(q ?? string.Empty), ct);
        return Results.Ok(result);
    }
}
