using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Clients.Queries;

public record GetClientProfileQuery(Guid ClientId) : IRequest<ClientProfileResponse?>;

public class GetClientProfileHandler(IAppDbContext db, ICurrentUser currentUser)
    : IRequestHandler<GetClientProfileQuery, ClientProfileResponse?>
{
    public async Task<ClientProfileResponse?> Handle(GetClientProfileQuery query, CancellationToken ct)
    {
        // RUN13 (D5/D6): an artist reads the health profile of their own clients only; 404 for any other, so the
        // page can tell "not yours" (404) from "no profile yet" (200, null).
        if (!await ArtistClientAccess.CanSeeAsync(db, currentUser, query.ClientId, ct))
            throw new NotFoundException(nameof(ClientProfile), query.ClientId);

        ClientProfile? profile = await db.ClientProfiles
            .FirstOrDefaultAsync(cp => cp.ClientId == query.ClientId, ct);

        return profile is null ? null : Map(profile);
    }

    internal static ClientProfileResponse Map(ClientProfile cp) =>
        new(cp.Id, cp.ClientId, cp.StudioId, cp.DateOfBirth,
            cp.MedicalNotes, cp.Allergies, cp.BodyMap.Locations, cp.UpdatedAt,
            cp.AllowCrossTenantRead);
}
