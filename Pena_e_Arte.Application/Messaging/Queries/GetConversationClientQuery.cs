using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Appointments.Queries;
using Pena_e_Arte.Application.Clients;
using Pena_e_Arte.Application.Designs;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Services;

namespace Pena_e_Arte.Application.Messaging.Queries;

/// <summary>The client on the other side of a conversation, for the staff member writing with them.</summary>
public record GetConversationClientQuery(Guid ConversationId) : IRequest<ConversationClientResponse>;

public class GetConversationClientHandler(IAppDbContext db, ICurrentUser user, TimeProvider clock)
    : IRequestHandler<GetConversationClientQuery, ConversationClientResponse>
{
    public async Task<ConversationClientResponse> Handle(GetConversationClientQuery query, CancellationToken ct)
    {
        // Four queries at most: the conversation, the client with their next appointment, its readiness, the design.
        Conversation conversation = await ConversationAccessGuard.LoadParticipantConversationAsync(db, query.ConversationId, user.UserId, ct);
        (Guid otherUserId, string otherRole) = conversation.OtherParticipant(user.UserId);
        if (otherRole != "client") throw new NotFoundException(nameof(Client), query.ConversationId);

        DateTime now = clock.GetUtcNow().UtcDateTime;
        bool isArtist = ArtistClientAccess.IsArtist(user);
        IQueryable<Guid> ownClients = ArtistClientAccess.OwnClientIds(db, user);
        var client = await db.Clients.AsNoTracking()
            .Where(c => c.UserId == otherUserId)
            .Select(c => new
            {
                c.Id,
                c.FirstName,
                c.LastName,
                // Consent forms are health data: an artist sees their own clients' only (ArtistClientAccess).
                MaySeeForms = !isArtist || ownClients.Contains(c.Id),
                Currency = db.Studios.Where(s => s.Id == c.StudioId).Select(s => s.Currency).First(),
                Next = db.Appointments
                    .Where(a => a.ClientId == c.Id && a.EndDate > now
                                && (a.Status == AppointmentStatus.Pending || a.Status == AppointmentStatus.Confirmed))
                    .OrderBy(a => a.Date)
                    .Select(a => new
                    {
                        a.Id,
                        a.Date,
                        a.DurationMinutes,
                        ServiceName = a.Service != null ? a.Service.Name : null,
                        ArtistName = a.Artist != null ? a.Artist.FirstName + " " + a.Artist.LastName : null,
                        a.Status,
                        a.DepositAmount,
                        ConsentFormId = db.ConsentForms.Where(f => f.AppointmentId == a.Id).Select(f => (Guid?)f.Id).FirstOrDefault(),
                    })
                    .FirstOrDefault(),
            })
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException(nameof(Client), query.ConversationId);

        ConversationClientAppointmentResponse? next = null;
        if (client.Next is { } a)
        {
            Dictionary<Guid, ReadinessFacts> readiness =
                await AppointmentReadinessReader.LoadAsync(db, db.Appointments.Where(x => x.Id == a.Id), ct);
            ReadinessFacts facts = readiness[a.Id];
            next = new ConversationClientAppointmentResponse(
                a.Id, a.Date, a.DurationMinutes, a.ServiceName, a.ArtistName, a.Status.ToString(),
                a.DepositAmount, client.Currency, AppointmentReadinessReader.DepositState(facts),
                client.MaySeeForms ? AppointmentReadinessReader.ConsentState(facts) : null,
                client.MaySeeForms ? a.ConsentFormId : null);
        }

        return new ConversationClientResponse(client.Id, client.FirstName, client.LastName, next, await LatestDesignAsync(client.Id, isArtist, ct));
    }

    /// <summary>The newest of the designs that the design list shows this caller: an artist's own, all for the owner.</summary>
    private async Task<ConversationClientDesignResponse?> LatestDesignAsync(Guid clientId, bool isArtist, CancellationToken ct)
    {
        Guid me = user.UserId;
        Design? design = await db.Designs.AsNoTracking()
            .Include(d => d.Revisions).ThenInclude(r => r.Approval)
            .Where(d => d.ClientId == clientId && (!isArtist || d.Artist.UserId == me))
            .OrderByDescending(d => d.CreatedAt)
            .FirstOrDefaultAsync(ct);
        if (design is null) return null;
        DesignProgress progress = DesignReviewState.Derive(design);
        return new ConversationClientDesignResponse(design.Id, design.Title, progress.Status, progress.WaitingOn.ToString());
    }
}

public class GetConversationClientValidator : AbstractValidator<GetConversationClientQuery>
{
    public GetConversationClientValidator() => RuleFor(x => x.ConversationId).NotEmpty();
}
