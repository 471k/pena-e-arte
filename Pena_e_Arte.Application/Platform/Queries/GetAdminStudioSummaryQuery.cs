using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Auth.TwoStep;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Platform.Queries;

public record GetAdminStudioSummaryQuery(Guid StudioId) : IRequest<AdminStudioSummaryResponse>;

public class GetAdminStudioSummaryHandler(IAppDbContext db, IIdentityService identity, ITwoStepService twoStep)
    : IRequestHandler<GetAdminStudioSummaryQuery, AdminStudioSummaryResponse>
{
    public async Task<AdminStudioSummaryResponse> Handle(
        GetAdminStudioSummaryQuery query,
        CancellationToken ct)
    {
        // IgnoreQueryFilters approved: usage #24 — admin cross-tenant studio summary
        // (studio + client/appointment/artist counts). AdminOnly. See architecture.md.
        Domain.Entities.Studio? studio = await db.Studios
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.Id == query.StudioId, ct);

        if (studio is null)
            throw new NotFoundException("Studio", query.StudioId);

        // Owner lookup — Approach A: Studio.OwnerEmail stores the owner's email directly,
        // no OwnerId/ApplicationUser join needed. Display name falls back to the
        // GivenName Identity claim set at registration, else the email itself.
        string ownerEmail = string.IsNullOrWhiteSpace(studio.OwnerEmail) ? "—" : studio.OwnerEmail;
        string? givenName = ownerEmail == "—" ? null : await identity.GetUserDisplayNameAsync(ownerEmail, ct);
        string ownerDisplayName = givenName ?? ownerEmail;

        // IgnoreQueryFilters also drops the soft-delete filter, so each count leaves the deleted rows out itself. The
        // artists are then the number the plan's limit uses (PlanLimitService).
        int artistCount = await db.Artists
            .IgnoreQueryFilters()
            .Where(a => a.StudioId == query.StudioId && a.DeletedAt == null)
            .CountAsync(ct);

        int clientCount = await db.Clients
            .IgnoreQueryFilters()
            .Where(c => c.StudioId == query.StudioId && c.DeletedAt == null)
            .CountAsync(ct);

        int appointmentCount = await db.Appointments
            .IgnoreQueryFilters()
            .Where(a => a.StudioId == query.StudioId && a.DeletedAt == null)
            .CountAsync(ct);

        // A6 — "visible on the studio's admin page" for a Failed refund; D07 carries the currency (never assumed)
        // and when it last changed, so the page can say what failed and when (HLP2, RUN6: the Stripe invoice
        // reference, always empty since W9-COL, is gone from the contract). Last 5, most recent
        // first. SubscriptionRefund is not a TenantEntity (same class as Subscription itself),
        // so this reads db.SubscriptionRefunds directly — no IgnoreQueryFilters() needed.
        List<RecentRefundResponse> recentRefunds = await db.SubscriptionRefunds
            .Where(r => r.StudioId == query.StudioId)
            .OrderByDescending(r => r.CreatedAt)
            .Take(5)
            .Select(r => new RecentRefundResponse(
                r.Amount, r.Currency, r.Status.ToString(), r.CreatedAt, r.UpdatedAt, r.FailureReason))
            .ToListAsync(ct);

        return new AdminStudioSummaryResponse(
            ownerEmail,
            ownerDisplayName,
            artistCount,
            clientCount,
            appointmentCount,
            recentRefunds,
            await StudioOwnerTwoStep.ReadAsync(identity, twoStep, studio, ct));
    }
}
