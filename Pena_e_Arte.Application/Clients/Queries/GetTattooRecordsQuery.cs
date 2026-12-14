using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Clients.Commands;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Clients.Queries;

public record GetTattooRecordsQuery(Guid ClientId) : IRequest<List<TattooRecordResponse>>;

public class GetTattooRecordsHandler(IAppDbContext db, IR2Service r2)
    : IRequestHandler<GetTattooRecordsQuery, List<TattooRecordResponse>>
{
    public async Task<List<TattooRecordResponse>> Handle(GetTattooRecordsQuery query, CancellationToken ct) =>
        (await db.TattooRecords
            .Where(t => t.ClientId == query.ClientId)
            .OrderByDescending(t => t.CompletedAt)
            .ToListAsync(ct))
            .Select(t => AddTattooRecordHandler.Map(t, r2))
            .ToList();
}
