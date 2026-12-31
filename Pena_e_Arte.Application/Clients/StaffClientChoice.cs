using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;

namespace Pena_e_Arte.Application.Clients;

/// <summary>
/// STAFF-BOOKING (26 Dec 2026): the client a member of staff names in a request. The id comes from the browser, so it is
/// looked up with the tenant's query filter on: a client of another studio gets the same answer as one that doesn't
/// exist. Not for a client's own request, which always uses the signed-in person's own row (RequireClientForUserAsync).
/// </summary>
internal static class StaffClientChoice
{
    internal const string ArchivedMessage = "This client is archived. Restore them first.";
    internal const string ErasureRequestedMessage = "This client's data is being deleted.";

    /// <summary>One of this studio's clients, else "not found".</summary>
    internal static async Task<Client> RequireStudioClientAsync(this IAppDbContext db, Guid clientId, CancellationToken ct) =>
        await db.Clients.AsNoTracking().FirstOrDefaultAsync(c => c.Id == clientId, ct)
        ?? throw new NotFoundException(nameof(Client), clientId);

    /// <summary>One of this studio's clients who can be booked: not archived, and not about to be erased.</summary>
    internal static async Task<Client> RequireBookableClientAsync(this IAppDbContext db, Guid clientId, CancellationToken ct)
    {
        Client client = await db.RequireStudioClientAsync(clientId, ct);
        if (client.ErasureRequestedAt is not null)
            throw new BusinessRuleViolationException(ErasureRequestedMessage);
        if (client.ArchivedAt is not null)
            throw new BusinessRuleViolationException(ArchivedMessage);
        return client;
    }
}
