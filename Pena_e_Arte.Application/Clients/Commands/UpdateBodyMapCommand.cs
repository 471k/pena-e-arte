using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Clients.Queries;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.ValueObjects;

namespace Pena_e_Arte.Application.Clients.Commands;

public record UpdateBodyMapCommand(Guid ClientId, UpdateBodyMapRequest Request)
    : IRequest<ClientProfileResponse>;

public class UpdateBodyMapHandler(IAppDbContext db, ICurrentUser currentUser)
    : IRequestHandler<UpdateBodyMapCommand, ClientProfileResponse>
{
    public async Task<ClientProfileResponse> Handle(UpdateBodyMapCommand command, CancellationToken ct)
    {
        // RUN13 (D5/D6): the body map is part of the health profile; same rule and the same 404 as a missing profile.
        if (!await ArtistClientAccess.CanSeeAsync(db, currentUser, command.ClientId, ct))
            throw new NotFoundException(nameof(ClientProfile), command.ClientId);

        ClientProfile? profile = await db.ClientProfiles
            .FirstOrDefaultAsync(cp => cp.ClientId == command.ClientId, ct);

        if (profile is null)
            throw new NotFoundException(nameof(ClientProfile), command.ClientId);

        profile.BodyMap = new BodyMap { Locations = command.Request.Locations };
        profile.UpdatedAt = DateTime.UtcNow;

        await db.SaveChangesAsync(ct);
        return GetClientProfileHandler.Map(profile);
    }
}
