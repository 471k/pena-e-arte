using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Clients.Commands;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Appointments;

/// <summary>
/// STAFF-BOOKING (26 Dec 2026): who a booking made by staff is with. An artist books only for themselves, whatever artist
/// the request names (the rule CreateClientCommand and CreateDesignCommand have too). An owner books for any active artist
/// of the studio. Null only when an owner or admin names no artist: "Let the studio choose", from the client's form.
/// </summary>
internal static class StaffBookingArtist
{
    internal const string InactiveMessage = "This artist isn't active. Choose another one.";

    internal static async Task<Guid?> ResolveAsync(
        IAppDbContext db, ICurrentUser currentUser, Guid? requestedArtistId, CancellationToken ct)
    {
        Guid? artistId = requestedArtistId;
        if (currentUser.Role == "artist")
        {
            artistId = await db.Artists
                .Where(a => a.UserId == currentUser.UserId)
                .Select(a => (Guid?)a.Id)
                .FirstOrDefaultAsync(ct)
                ?? throw new ForbiddenException();
        }

        if (artistId is not Guid chosen)
            return null;

        Artist artist = await CreateClientHandler.ResolveActiveArtistAsync(db, chosen, ct, InactiveMessage);
        return artist.Id;
    }
}
