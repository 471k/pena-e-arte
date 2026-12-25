using MediatR;
using Pena_e_Arte.Application.Feedback.Commands;
using Pena_e_Arte.Application.Feedback.Queries;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;

namespace Pena_e_Arte.API.Endpoints;

public static class FeedbackEndpoints
{
    public static void MapFeedbackEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/feedback", SubmitFeedback)
            .RequireAuthorization("ClientAndAbove")
            .RequireRateLimiting("support-write");

        RouteGroupBuilder mine = app.MapGroup("/api/v1/feedback")
            .RequireAuthorization("ClientAndAbove");

        mine.MapGet("mine", GetMyFeedbackReports);
        mine.MapGet("{id:guid}/messages", GetFeedbackMessages);
        mine.MapPost("{id:guid}/messages", PostFeedbackMessage);

        RouteGroupBuilder group = app.MapGroup("/api/v1/platform/feedback")
            .RequireAuthorization("AdminOnly");

        group.MapGet("", GetFeedbackReports);
        group.MapPatch("{id:guid}/status", UpdateFeedbackStatus);
        // SUPPORT-ASSISTANT 17.2. The chat's figures are free to read; its text needs a reason, and leaves a trace.
        group.MapGet("assignees", GetAssignees);
        group.MapPatch("{id:guid}/assignee", AssignFeedback);
        group.MapGet("{id:guid}/chat", GetChatFigures);
        group.MapPost("{id:guid}/chat/read", ReadChat);
    }

    private static async Task<IResult> GetAssignees(ISender mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new GetPlatformAdminsQuery(), ct));

    private static async Task<IResult> AssignFeedback(Guid id, AssignFeedbackRequest request, ISender mediator, CancellationToken ct)
    {
        await mediator.Send(new AssignFeedbackCommand(id, request.UserId), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> GetChatFigures(Guid id, ISender mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new GetSupportChatFiguresQuery(id), ct));

    private static async Task<IResult> ReadChat(Guid id, ReadSupportChatRequest request, ISender mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new ReadSupportChatCommand(id, request.Reason), ct));

    private static async Task<IResult> SubmitFeedback(
        SubmitFeedbackRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        MyFeedbackReportResponse result = await mediator.Send(new SubmitFeedbackCommand(request), ct);
        return Results.Created($"/api/v1/feedback/{result.Id}", result);
    }

    private static async Task<IResult> GetFeedbackReports(
        ISender mediator,
        CancellationToken ct,
        string? type = null,
        string? status = null,
        string? source = null,
        string? reader = null,
        string? assignee = null)
    {
        List<FeedbackReportResponse> result =
            await mediator.Send(new GetFeedbackReportsQuery(type, status, source, reader, assignee), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> UpdateFeedbackStatus(
        Guid id,
        UpdateFeedbackStatusRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        FeedbackReportResponse result =
            await mediator.Send(new UpdateFeedbackStatusCommand(id, request), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetMyFeedbackReports(
        ISender mediator,
        CancellationToken ct,
        string? type = null)
    {
        List<MyFeedbackReportResponse> result = await mediator.Send(new GetMyFeedbackReportsQuery(type), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetFeedbackMessages(
        Guid id,
        ISender mediator,
        CancellationToken ct)
    {
        List<FeedbackMessageResponse> result = await mediator.Send(new GetFeedbackMessagesQuery(id), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> PostFeedbackMessage(
        Guid id,
        PostFeedbackMessageRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        FeedbackMessageResponse result =
            await mediator.Send(new PostFeedbackMessageCommand(id, request), ct);
        return Results.Created($"/api/v1/feedback/{id}/messages/{result.Id}", result);
    }
}
