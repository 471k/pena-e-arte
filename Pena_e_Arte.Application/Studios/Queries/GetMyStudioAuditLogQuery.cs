using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Studios.Queries;

/// <summary>
/// Owner-facing read-only view of recent actions on their own studio. Explicitly filters
/// by StudioId == the caller's own tenant — AuditLogEntry has no query filter to rely on
/// (see architecture.md), so this handler is the only thing standing between an owner and
/// every other studio's audit rows. Never trust the absence of a global filter to do this
/// scoping automatically.
///
/// Leaves out what happens to a request that went to the TattooOS team: it may be about this owner, and the person was
/// told that the studio won't see it (SUPPORT-ASSISTANT 17.1). The admin's log has every entry.
///
/// From and To are calendar DAYS in UTC, both inclusive, the same rule as the admin GetAuditLogQuery (#403, D01):
/// To = 2026-11-14 covers that whole UTC day, up to but not including 00:00 on the 15th. Only the date part of
/// either value is used. Before 28 Nov this compared CreatedAt &lt;= to, so a date-only To ended at 00:00 and
/// dropped its own day (latent: the owner card sends no dates).
/// </summary>
public record GetMyStudioAuditLogQuery(
    string? Action = null,
    DateTime? From = null,
    DateTime? To = null,
    int Page = 1,
    int PageSize = 20)
    : IRequest<AuditLogPageResponse>;

/// <summary>
/// The admin GetAuditLogValidator's range rule, copied: a To day before the From day is refused (422 through
/// ValidationBehavior) instead of silently returning an empty page. Days compare by date only, like the handler.
/// Page and PageSize need no rule: the handler clamps them (Page at least 1, PageSize 1..100), as the admin one does.
/// </summary>
public class GetMyStudioAuditLogValidator : AbstractValidator<GetMyStudioAuditLogQuery>
{
    public GetMyStudioAuditLogValidator()
    {
        RuleFor(x => x.To!.Value.Date)
            .GreaterThanOrEqualTo(x => x.From!.Value.Date)
            .When(x => x.From.HasValue && x.To.HasValue)
            .WithMessage("'to' must not be before 'from'.");
    }
}

public class GetMyStudioAuditLogHandler(IAppDbContext db, ICurrentTenant tenant)
    : IRequestHandler<GetMyStudioAuditLogQuery, AuditLogPageResponse>
{
    public async Task<AuditLogPageResponse> Handle(GetMyStudioAuditLogQuery query, CancellationToken ct)
    {
        IQueryable<AuditLogEntry> q = db.AuditLogEntries
            .AsNoTracking()
            .Where(a => a.StudioId == tenant.StudioId)
            .Where(a => a.TargetType != AuditTargetTypes.FeedbackReport
                || db.FeedbackReports.Any(r => r.Id == a.TargetId && r.StudioId == tenant.StudioId && r.RoutedTo == SupportRoute.StudioOwner));

        if (!string.IsNullOrWhiteSpace(query.Action))
            q = q.Where(a => a.Action == query.Action);
        if (query.From is DateTime from)
        {
            DateTime fromDay = DateTime.SpecifyKind(from.Date, DateTimeKind.Utc);
            q = q.Where(a => a.CreatedAt >= fromDay);
        }
        if (query.To is DateTime to)
        {
            // Exclusive upper bound at the START of the next day, so the whole end day is included.
            DateTime dayAfterTo = DateTime.SpecifyKind(to.Date.AddDays(1), DateTimeKind.Utc);
            q = q.Where(a => a.CreatedAt < dayAfterTo);
        }

        int totalCount = await q.CountAsync(ct);

        int page = Math.Max(1, query.Page);
        int pageSize = Math.Clamp(query.PageSize, 1, 100);

        List<AuditLogEntryResponse> items = await q
            .OrderByDescending(a => a.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(a => new AuditLogEntryResponse(
                a.Id, a.ActorUserId, a.ActorRole, a.Action, a.TargetType,
                a.TargetId, a.StudioId, a.Metadata, a.CreatedAt))
            .ToListAsync(ct);

        return new AuditLogPageResponse(items, totalCount, page, pageSize);
    }
}
