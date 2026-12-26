using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Files;
using Pena_e_Arte.Application.Payments;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Feedback.Queries;

/// <summary>The support requests sent to the owner's studio, newest first.</summary>
/// <param name="Status">A <see cref="FeedbackStatus"/> by its name; null for all.</param>
/// <param name="From">First day it was sent, in the studio's own time zone, like the payments list.</param>
/// <param name="To">Last day, included.</param>
public record GetStudioSupportRequestsQuery(
    string? Status = null, DateOnly? From = null, DateOnly? To = null, int Page = 1, int PageSize = GetStudioSupportRequestsQuery.DefaultPageSize)
    : IRequest<StudioSupportRequestPageResponse>
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
}

public class GetStudioSupportRequestsValidator : AbstractValidator<GetStudioSupportRequestsQuery>
{
    public GetStudioSupportRequestsValidator()
    {
        RuleFor(q => q.Status)
            .Must(s => s is null || Enum.GetNames<FeedbackStatus>().Contains(s, StringComparer.Ordinal))
            .WithMessage($"Status must be one of: {string.Join(", ", Enum.GetNames<FeedbackStatus>())}.");
        RuleFor(q => q.To)
            .GreaterThanOrEqualTo(q => q.From).WithMessage("To must be on or after From.")
            .When(q => q.From is not null && q.To is not null);
        RuleFor(q => q.Page).GreaterThanOrEqualTo(1);
        RuleFor(q => q.PageSize).InclusiveBetween(1, GetStudioSupportRequestsQuery.MaxPageSize);
    }
}

public class GetStudioSupportRequestsHandler(IAppDbContext db, ICurrentTenant tenant, IR2Service r2)
    : IRequestHandler<GetStudioSupportRequestsQuery, StudioSupportRequestPageResponse>
{
    public async Task<StudioSupportRequestPageResponse> Handle(GetStudioSupportRequestsQuery query, CancellationToken ct)
    {
        IQueryable<FeedbackReport> requests = db.FeedbackReports.AsNoTracking().SentToStudio(tenant);
        if (query.Status is not null)
        {
            FeedbackStatus status = Enum.Parse<FeedbackStatus>(query.Status);
            requests = requests.Where(r => r.Status == status);
        }
        if (query.From is not null || query.To is not null)
        {
            string? timezone = await db.Studios.Where(s => s.Id == tenant.StudioId).Select(s => s.Timezone).FirstOrDefaultAsync(ct);
            StudioPeriod period = StudioPeriod.Resolve(query.From, query.To, timezone);
            if (period.FromUtc is DateTime from) requests = requests.Where(r => r.CreatedAt >= from);
            if (period.ToUtcExclusive is DateTime to) requests = requests.Where(r => r.CreatedAt < to);
        }

        int total = await requests.CountAsync(ct);
        // The names come from this studio's own records: the tenant filter on Clients and Artists applies.
        List<StudioSupportRequestResponse> items = await requests
            .OrderByDescending(r => r.CreatedAt).ThenBy(r => r.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(r => new StudioSupportRequestResponse(
                r.Id, r.Type.ToString(), r.Title, r.Body, r.Status.ToString(), r.StudioName, r.SubmitterRole,
                db.Clients.Where(c => c.UserId == r.SubmitterUserId).Select(c => c.FirstName + " " + c.LastName).FirstOrDefault()
                    ?? db.Artists.Where(a => a.UserId == r.SubmitterUserId).Select(a => a.FirstName + " " + a.LastName).FirstOrDefault(),
                db.Clients.Where(c => c.UserId == r.SubmitterUserId).Select(c => (Guid?)c.Id).FirstOrDefault(),
                r.Category.ToString(), r.CreatedAt, r.ResolvedAt,
                r.ChatReads.OrderBy(l => l.ReadAt).Select(l => l.ReadAt).ToList(),
                r.AttachmentUrls, r.RemovedPictureCount))
            .ToListAsync(ct);

        return new StudioSupportRequestPageResponse(
            items.Select(i => i with { AttachmentUrls = r2.GetReadUrls(i.AttachmentUrls) }).ToList(), total, query.Page, query.PageSize);
    }
}
