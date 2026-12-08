using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;

namespace Pena_e_Arte.Application.Clients.Queries;

public record GetClientsQuery(string? Search, bool IncludeArchived = false) : IRequest<List<ClientResponse>>;

public class GetClientsHandler(IAppDbContext db)
    : IRequestHandler<GetClientsQuery, List<ClientResponse>>
{
    public async Task<List<ClientResponse>> Handle(GetClientsQuery query, CancellationToken ct)
    {
        IQueryable<Domain.Entities.Client> q = db.Clients;

        // ArchivedAt is deliberately NOT part of any EF Core query filter (see Client.ArchivedAt's
        // doc comment) — it's applied here as an explicit, opt-out Where so a client's other
        // navigations (appointments, payments, consent forms) keep resolving normally everywhere
        // except this default list view.
        if (!query.IncludeArchived)
            q = q.Where(c => c.ArchivedAt == null);

        // The same rule as the staff quick search (ClientSearch): its "See all N clients" row lands here with the
        // text it searched for, and must find the same N people. Full name, email, or phone from three digits.
        if (!string.IsNullOrWhiteSpace(query.Search))
            q = q.WhereMatches(query.Search);

        // Server-side projection, not .Include(c => c.Artist) + in-memory Map() — this list is
        // hit on every ClientListPage load and can run to hundreds/thousands of rows per
        // studio; only the columns ClientResponse actually needs are selected instead of
        // materializing full Client and Artist entities. ArtistId is the client's own scalar
        // FK (never masked by a soft-deleted artist). ArtistName's DeletedAt check is explicit
        // rather than relying on Artist's global query filter to apply inside a Select
        // projection — unlike .Include(), filter propagation into a projected navigation isn't
        // reliable, confirmed by a failing test without this check.
        return await q
            .OrderBy(c => c.LastName).ThenBy(c => c.FirstName)
            .Select(c => new ClientResponse(
                c.Id, c.StudioId, c.FirstName, c.LastName, c.Email, c.Phone, c.CreatedAt, c.UserId,
                c.ArtistId,
                c.Artist != null && c.Artist.DeletedAt == null
                    ? c.Artist.FirstName + " " + c.Artist.LastName
                    : null,
                c.ErasureRequestedAt, c.ArchivedAt))
            .ToListAsync(ct);
    }
}
