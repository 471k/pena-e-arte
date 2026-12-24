using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Feedback.Queries;

/// <summary>The admin's inbox, newest first. Every filter is optional.</summary>
/// <param name="Source">A <see cref="SupportSource"/> by its name.</param>
/// <param name="Reader">A <see cref="SupportRoute"/> by its name.</param>
/// <param name="Assignee">An admin's user id, or <see cref="Nobody"/>.</param>
public record GetFeedbackReportsQuery(
    string? Type = null, string? Status = null, string? Source = null, string? Reader = null, string? Assignee = null)
    : IRequest<List<FeedbackReportResponse>>
{
    public const string Nobody = "none";
}

public class GetFeedbackReportsValidator : AbstractValidator<GetFeedbackReportsQuery>
{
    public GetFeedbackReportsValidator()
    {
        RuleFor(q => q.Source).Must(IsNameOf<SupportSource>)
            .WithMessage($"Source must be one of: {string.Join(", ", Enum.GetNames<SupportSource>())}.");
        RuleFor(q => q.Reader).Must(IsNameOf<SupportRoute>)
            .WithMessage($"Reader must be one of: {string.Join(", ", Enum.GetNames<SupportRoute>())}.");
        RuleFor(q => q.Assignee).Must(a => a is null or GetFeedbackReportsQuery.Nobody || Guid.TryParse(a, out _))
            .WithMessage("Assignee must be an admin's id, or \"none\".");
    }

    private static bool IsNameOf<T>(string? value) where T : struct, Enum =>
        value is null || Enum.GetNames<T>().Contains(value, StringComparer.Ordinal);
}

public class GetFeedbackReportsHandler(IAppDbContext db, IR2Service r2)
    : IRequestHandler<GetFeedbackReportsQuery, List<FeedbackReportResponse>>
{
    public async Task<List<FeedbackReportResponse>> Handle(GetFeedbackReportsQuery query, CancellationToken ct)
    {
        IQueryable<FeedbackReport> q = db.FeedbackReports.OrderByDescending(r => r.CreatedAt);

        if (!string.IsNullOrEmpty(query.Type) && Enum.TryParse(query.Type, ignoreCase: true, out FeedbackType type))
            q = q.Where(r => r.Type == type);

        if (!string.IsNullOrEmpty(query.Status) && Enum.TryParse(query.Status, ignoreCase: true, out FeedbackStatus status))
            q = q.Where(r => r.Status == status);

        if (query.Source is not null)
        {
            SupportSource source = Enum.Parse<SupportSource>(query.Source);
            q = q.Where(r => r.Source == source);
        }

        if (query.Reader is not null)
        {
            SupportRoute reader = Enum.Parse<SupportRoute>(query.Reader);
            q = q.Where(r => r.RoutedTo == reader);
        }

        if (query.Assignee is not null)
        {
            Guid? assignee = query.Assignee == GetFeedbackReportsQuery.Nobody ? null : Guid.Parse(query.Assignee);
            q = q.Where(r => r.AssignedToUserId == assignee);
        }

        return await FeedbackInbox.ReadAsync(q, db, r2, ct);
    }
}
