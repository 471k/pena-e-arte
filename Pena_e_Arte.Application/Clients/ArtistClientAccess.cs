using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Clients;

/// <summary>
/// Which clients' health data an artist may see (RUN13, Phi 16 Dec 2026, D4-D6). Health data is the intake forms
/// (list, detail, attachment link), the consent forms (list, detail, PDF link) and the client health profile (read
/// and write: details and body map). Use it for any new health-data read or write by an artist.
///
/// An artist's "own" client: the client's assigned artist is them (<c>Client.ArtistId</c>), or they have any
/// appointment with the client in this studio, whatever its status (<c>Appointment.ArtistId</c>; a soft-deleted
/// appointment doesn't count, the global filter hides it). Owners and admins see every client, as before. Clients
/// are narrowed by their own rule in each handler (their own record only), so this helper leaves them alone.
///
/// No access means 404, never 403 (D6, the GetPaymentByAppointmentQuery precedent): a guessed id confirms nothing.
/// A list simply leaves the rows out. Check BEFORE a signed file link is made, so no response the artist can't open
/// carries one. Every read is tenant-filtered: a client or appointment of another studio is invisible.
///
/// The client list, contact details, appointments, tattoo records, designs and messages stay studio-wide for
/// artists (D5): only the health surfaces above are narrowed.
/// </summary>
public static class ArtistClientAccess
{
    /// <summary>True when the caller is not an artist, or is an artist whose own client this is (D4).</summary>
    public static async Task<bool> CanSeeAsync(
        IAppDbContext db, ICurrentUser currentUser, Guid clientId, CancellationToken ct)
    {
        if (!IsArtist(currentUser)) return true;
        return await OwnClientIds(db, currentUser).AnyAsync(id => id == clientId, ct);
    }

    /// <summary>Whether the narrowing applies to this caller at all (artists only).</summary>
    public static bool IsArtist(ICurrentUser currentUser) => currentUser.Role == "artist";

    /// <summary>
    /// The ids of the calling artist's own clients in the current studio, as a query to compose into a list
    /// (<c>q.Where(f => own.Contains(f.ClientId))</c>), so the filter runs in SQL. An artist login with no Artist
    /// row in this studio owns no client. Only meaningful for an artist: check <see cref="IsArtist"/> first.
    /// </summary>
    public static IQueryable<Guid> OwnClientIds(IAppDbContext db, ICurrentUser currentUser)
    {
        Guid userId = currentUser.UserId;
        IQueryable<Guid> myArtistIds = db.Artists.Where(a => a.UserId == userId).Select(a => a.Id);
        return db.Clients
            .Where(c => (c.ArtistId != null && myArtistIds.Contains(c.ArtistId.Value))
                        || db.Appointments.Any(a => a.ClientId == c.Id
                                                    && a.ArtistId != null
                                                    && myArtistIds.Contains(a.ArtistId.Value)))
            .Select(c => c.Id);
    }
}
