using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Services;

namespace Pena_e_Arte.Application.Common;

public static class ClientAccountExtensions
{
    /// <summary>
    /// Resolves the tenant's Client record for the logged-in user.
    /// Primary match is Client.UserId. Without one, a record the studio itself keeps under
    /// the account's email is linked to the account, but only once that email is confirmed:
    /// usually <see cref="ClientRecordLinker"/> has done that already, at the confirmation;
    /// this covers a record the studio adds later.
    /// Tenant query filters apply — this never crosses studios.
    /// </summary>
    public static async Task<Client?> FindClientForUserAsync(
        this IAppDbContext db, ICurrentUser currentUser, CancellationToken ct)
    {
        Client? client = await db.Clients
            .FirstOrDefaultAsync(c => c.UserId == currentUser.UserId, ct);
        if (client is not null) return client;

        if (!currentUser.EmailConfirmed || string.IsNullOrEmpty(currentUser.Email)) return null;

        client = await db.Clients
            .FirstOrDefaultAsync(c => c.UserId == null && c.Email == currentUser.Email, ct);

        if (client is null || !EmailAddress.Same(client.Email, currentUser.Email)) return null;

        client.UserId = currentUser.UserId;
        client.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return client;
    }

    /// <summary>
    /// <see cref="FindClientForUserAsync"/> for a command that can't go on without the client's record.
    /// A client whose email isn't confirmed gets <see cref="EmailNotConfirmedException"/>, which says what to
    /// do; whether the studio keeps a record under that address is not part of the answer.
    /// </summary>
    public static async Task<Client> RequireClientForUserAsync(
        this IAppDbContext db, ICurrentUser currentUser, CancellationToken ct)
    {
        Client? client = await db.FindClientForUserAsync(currentUser, ct);
        if (client is not null) return client;

        if (currentUser.Role == "client" && !currentUser.EmailConfirmed)
            throw new EmailNotConfirmedException();

        throw new NotFoundException(nameof(Client), currentUser.UserId);
    }

    /// <summary>
    /// Approved exception #5 — the record a studio holds under an email, whatever its account and even when it was
    /// deleted: (StudioId, Email) is unique over all of them, so this is what decides whether a new record can be
    /// created. The index ignores accents like the comparison here, so the record can carry an address that only looks the
    /// same. For that decision only; a record is linked by <see cref="ClientRecordLinker"/>. Not tracked.
    /// </summary>
    public static Task<Client?> FindClientByEmailAtStudioAsync(
        this IAppDbContext db, Guid studioId, string email, CancellationToken ct) =>
        db.Clients.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(c => c.StudioId == studioId && c.Email == email, ct);

    /// <summary>
    /// Approved exception #5 (see docs/claude/database.md "Tenant Isolation Rules"):
    /// looks up a user's Client membership at a studio OTHER than the one currently
    /// scoped by the request's JWT, for the multi-studio "switch active studio" flow.
    /// Must never be used to read another tenant's data — only to check/create the
    /// caller's OWN membership at a studio they explicitly asked to join.
    /// </summary>
    public static Task<Client?> FindClientForUserAtStudioAsync(
        this IAppDbContext db, Guid userId, Guid studioId, CancellationToken ct) =>
        db.Clients.IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.UserId == userId && c.StudioId == studioId && c.DeletedAt == null, ct);

    /// <summary>
    /// Approved exception #5 — finds the user's oldest Client record across ALL
    /// studios, used only to seed name/email/phone when auto-provisioning a new
    /// membership at a studio they've never joined. Never used to copy medical data.
    /// </summary>
    public static Task<Client?> FindAnyClientRecordForUserAsync(
        this IAppDbContext db, Guid userId, CancellationToken ct) =>
        db.Clients.IgnoreQueryFilters()
            .Where(c => c.UserId == userId && c.DeletedAt == null)
            .OrderBy(c => c.CreatedAt)
            .FirstOrDefaultAsync(ct);

    /// <summary>
    /// Approved exception #5 (see docs/claude/database.md "Tenant Isolation Rules") — same class
    /// of usage as FindClientForUserAtStudioAsync/FindAnyClientRecordForUserAsync above. Finds
    /// EVERY live Client record for a user across every studio they belong to. Used by right-to-
    /// erasure (fan out the erasure/cancel/export action to every studio relationship, not just
    /// the caller's active tenant) — never used to read or copy medical data between studios.
    /// </summary>
    public static Task<List<Client>> FindAllClientRecordsForUserAsync(
        this IAppDbContext db, Guid userId, CancellationToken ct) =>
        db.Clients.IgnoreQueryFilters()
            .Where(c => c.UserId == userId && c.DeletedAt == null)
            .ToListAsync(ct);
}
