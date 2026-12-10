using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Auth;

/// <summary>
/// OPT3 (10 Dec 2026): the signed-in client's own <c>Client</c> row at one of their studios, for the notification
/// sheet (the campaign switch is <c>Client.MarketingOptIn</c> and a link-set reminder row sits under the Client id).
/// <para>Call only after the studio membership check (<c>IIdentityService.GetTenantIdsAsync</c>). The studio may not be
/// the caller's active tenant, so the tenant is set to it (the waitlist claim and preference link precedent) and the
/// read goes through the normal tenant filter: no <c>IgnoreQueryFilters</c>. The user id and studio id are both
/// matched explicitly. Null when the caller has no Client row there (an owner or artist who is also a member).</para>
/// </summary>
internal static class ClientStudioRow
{
    public static Task<Client?> FindAsync(
        IAppDbContext db, ICurrentTenant tenant, Guid userId, Guid studioId, CancellationToken ct)
    {
        tenant.SetTenant(studioId);
        return db.Clients
            .Where(c => c.UserId == userId && c.StudioId == studioId)
            .OrderBy(c => c.CreatedAt)
            .FirstOrDefaultAsync(ct);
    }
}
