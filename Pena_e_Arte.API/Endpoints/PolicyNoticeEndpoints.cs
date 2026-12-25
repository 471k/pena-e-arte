using MediatR;
using Pena_e_Arte.Application.Legal.Commands;
using Pena_e_Arte.Application.Legal.Queries;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;

namespace Pena_e_Arte.API.Endpoints;

/// <summary>
/// PRIVACY-NOTICE: the caller's own notice before a legal text changes. For all four roles, whatever the studio's plan or
/// status (<c>TenantMiddleware</c> lets this address through). The admin's counts are in <see cref="PlatformEndpoints"/>.
/// </summary>
public static class PolicyNoticeEndpoints
{
    public static void MapPolicyNoticeEndpoints(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/v1/policy-notice");

        group.MapGet("/", GetPolicyNotice).RequireAuthorization("ClientAndAbove");
        group.MapPost("/dismiss", DismissPolicyNotice).RequireAuthorization("ClientAndAbove");
    }

    private static async Task<IResult> GetPolicyNotice(ISender mediator, CancellationToken ct)
    {
        PolicyNoticeResponse? notice = await mediator.Send(new GetPolicyNoticeQuery(), ct);
        return notice is null ? Results.NoContent() : Results.Ok(notice);
    }

    private static async Task<IResult> DismissPolicyNotice(
        DismissPolicyNoticeRequest request, ISender mediator, CancellationToken ct)
    {
        await mediator.Send(new DismissPolicyNoticeCommand(request.Key), ct);
        return Results.NoContent();
    }
}
