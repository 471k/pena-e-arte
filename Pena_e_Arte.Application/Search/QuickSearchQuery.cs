using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Clients;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Services;

namespace Pena_e_Arte.Application.Search;

/// <summary>
/// PB4: the staff quick search (Ctrl K), GET /api/v1/search?q= (ArtistAndAbove). Finds the studio's clients and
/// upcoming appointments by a client's name (clients also by email and phone), at most
/// <see cref="MaxPerGroup"/> of each. For clients it also says how many match in all, so the search can offer
/// "See all N clients", which opens the client list with the same text.
///
/// It shows nobody anything they can't already open, and mirrors the two lists it shortcuts:
/// clients as GET /clients does (the whole studio's, archived ones left out); appointments as GET /appointments
/// does (an artist only ever gets their own). Both are tenant-scoped by the global query filters, so a platform
/// admin outside a support view finds nothing here; studios are searched on the admin's own page.
///
/// The search text is a person's name, an email or a phone number: this handler logs nothing.
/// </summary>
public record QuickSearchQuery(string Q) : IRequest<QuickSearchResponse>
{
    public const int MinLength = 2;
    public const int MaxLength = 64;
    public const int MaxPerGroup = 5;
}

public class QuickSearchHandler(IAppDbContext db, ICurrentUser currentUser, TimeProvider time)
    : IRequestHandler<QuickSearchQuery, QuickSearchResponse>
{
    private sealed record ClientRow(Guid Id, string FirstName, string LastName, string Email, string? Phone);

    public async Task<QuickSearchResponse> Handle(QuickSearchQuery query, CancellationToken ct)
    {
        string search = query.Q.Trim().ToLower();

        // The same people GET /clients?search= finds (ClientSearch), archived ones left out as on that list.
        IQueryable<Client> matching = db.Clients
            .Where(c => c.ArchivedAt == null)
            .WhereMatches(search);

        List<ClientRow> clients = await matching
            .OrderBy(c => c.LastName).ThenBy(c => c.FirstName).ThenBy(c => c.Id)
            .Take(QuickSearchQuery.MaxPerGroup)
            .Select(c => new ClientRow(c.Id, c.FirstName, c.LastName, c.Email, c.Phone))
            .ToListAsync(ct);

        // A page that is not full is every match, so only a full one costs a second query.
        int clientTotal = clients.Count < QuickSearchQuery.MaxPerGroup
            ? clients.Count
            : await matching.CountAsync(ct);

        return new QuickSearchResponse(
            clients
                .Select(c => new QuickSearchClientResponse(
                    c.Id, $"{c.FirstName} {c.LastName}".Trim(), ContactMask.PhoneLast4(c.Phone), ContactMask.Email(c.Email)))
                .ToList(),
            await UpcomingAppointmentsAsync(search, ct),
            clientTotal);
    }

    private async Task<List<QuickSearchAppointmentResponse>> UpcomingAppointmentsAsync(string search, CancellationToken ct)
    {
        DateTime now = time.GetUtcNow().UtcDateTime;

        // "Upcoming" includes a session that has started and not ended: it is the one staff look for most.
        IQueryable<Appointment> q = db.Appointments
            .Where(a => a.EndDate >= now)
            .Where(a => a.Status == AppointmentStatus.Pending || a.Status == AppointmentStatus.Confirmed);

        if (currentUser.Role == "artist")
        {
            // The same rule as GetAppointmentsHandler: an artist only ever sees their own sessions, and an artist
            // account without a profile sees none (a null id would match every unassigned request).
            Guid? myArtistId = await db.Artists
                .Where(a => a.UserId == currentUser.UserId)
                .Select(a => (Guid?)a.Id)
                .FirstOrDefaultAsync(ct);
            if (myArtistId is null) return [];

            q = q.Where(a => a.ArtistId == myArtistId);
        }

        return await q
            .Where(a => (a.Client.FirstName + " " + a.Client.LastName).ToLower().Contains(search))
            .OrderBy(a => a.Date).ThenBy(a => a.Id)
            .Take(QuickSearchQuery.MaxPerGroup)
            .Select(a => new QuickSearchAppointmentResponse(
                a.Id,
                a.Client.FirstName + " " + a.Client.LastName,
                a.Date,
                a.Service != null ? a.Service.Name : null))
            .ToListAsync(ct);
    }
}

public class QuickSearchValidator : AbstractValidator<QuickSearchQuery>
{
    public QuickSearchValidator()
    {
        RuleFor(x => x.Q)
            .Must(q => q is not null && q.Trim().Length >= QuickSearchQuery.MinLength)
            .WithMessage($"Type at least {QuickSearchQuery.MinLength} characters to search.")
            .Must(q => q is null || q.Trim().Length <= QuickSearchQuery.MaxLength)
            .WithMessage($"Search for at most {QuickSearchQuery.MaxLength} characters.");
    }
}
