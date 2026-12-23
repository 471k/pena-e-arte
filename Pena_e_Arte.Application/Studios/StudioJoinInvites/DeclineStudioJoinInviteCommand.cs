using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Services;

namespace Pena_e_Arte.Application.Studios.StudioJoinInvites;

public record DeclineStudioJoinInviteCommand(Guid InviteId) : IRequest;

public class DeclineStudioJoinInviteHandler(IAppDbContext db, ICurrentUser currentUser)
    : IRequestHandler<DeclineStudioJoinInviteCommand>
{
    public async Task Handle(DeclineStudioJoinInviteCommand command, CancellationToken ct)
    {
        // An invite is addressed to an email: only someone who confirmed that email can answer it.
        if (!currentUser.EmailConfirmed)
            throw new EmailNotConfirmedException();

        if (currentUser.Email is null)
            throw new NotFoundException(nameof(StudioJoinInvite), command.InviteId);

        // IgnoreQueryFilters: invites are cross-tenant by nature — see AppDbContext.
        // Plain == (not .ToLower()) — MySQL's default collation is already case-insensitive,
        // and .ToLower() on both sides would prevent the invited-email index from being used
        // (see ix_studio_join_invites_invited_email) for no behavioral benefit.
        StudioJoinInvite? invite = await db.StudioJoinInvites.IgnoreQueryFilters()
            .FirstOrDefaultAsync(i =>
                i.Id == command.InviteId
                && i.InvitedEmail == currentUser.Email, ct);

        // The collation ignores accents too, and those make a different address.
        if (invite is null || !EmailAddress.Same(invite.InvitedEmail, currentUser.Email)
            || invite.Status != StudioJoinInviteStatus.Pending)
            throw new NotFoundException(nameof(StudioJoinInvite), command.InviteId);

        invite.Status = StudioJoinInviteStatus.Declined;
        invite.RespondedAt = DateTime.UtcNow;

        await db.SaveChangesAsync(ct);
    }
}
