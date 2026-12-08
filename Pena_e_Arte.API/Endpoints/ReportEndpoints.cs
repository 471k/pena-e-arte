using MediatR;
using Pena_e_Arte.Application.Reports.Queries;
using Pena_e_Arte.Contracts.Responses;

namespace Pena_e_Arte.API.Endpoints;

public static class ReportEndpoints
{
    public static void MapReportEndpoints(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/v1/reports")
            .RequireAuthorization();

        group.MapGet("/revenue-summary", GetRevenueSummary).RequireAuthorization("OwnerOnly");
        group.MapGet("/revenue/export.csv", ExportRevenueCsv).RequireAuthorization("OwnerOnly");
        group.MapGet("/my-earnings", GetMyEarnings).RequireAuthorization("ArtistAndAbove");
        group.MapGet("/monthly-summaries", GetMonthlySummaries).RequireAuthorization("OwnerOnly");
    }

    // W6: the stored monthly summaries, newest first (the last 12).
    private static async Task<IResult> GetMonthlySummaries(ISender mediator, CancellationToken ct)
    {
        IReadOnlyList<OwnerMonthlySummaryResponse> result = await mediator.Send(new GetMonthlySummariesQuery(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetRevenueSummary(
        DateTime? from,
        DateTime? to,
        ISender mediator,
        CancellationToken ct)
    {
        RevenueSummaryResponse result = await mediator.Send(new GetRevenueSummaryQuery(from, to), ct);
        return Results.Ok(result);
    }

    // from/to are studio-local calendar dates (yyyy-MM-dd), not instants (E05b-1, O08).
    private static async Task<IResult> ExportRevenueCsv(
        DateOnly? from,
        DateOnly? to,
        string? search,
        string? status,
        ISender mediator,
        CancellationToken ct)
    {
        string csv = await mediator.Send(new ExportRevenueCsvQuery(from, to, search, status), ct);
        return Results.Content(csv, "text/csv; charset=utf-8");
    }

    private static async Task<IResult> GetMyEarnings(
        DateTime? from,
        DateTime? to,
        ISender mediator,
        CancellationToken ct)
    {
        ArtistEarningsResponse result = await mediator.Send(new GetMyEarningsQuery(from, to), ct);
        return Results.Ok(result);
    }
}
