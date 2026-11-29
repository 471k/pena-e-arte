using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;

namespace Pena_e_Arte.Application.Platform.Queries;

/// <summary>
/// Every studio as a picker option (id, name, active), ordered by name. AdminOnly, cross-tenant.
/// Feeds the platform pages' studio dropdowns (audit log, referral codes), which used to download the
/// whole wide studio list for two fields (D08, 29 Nov 2026).
///
/// Never paged, on purpose: a select of names stays small at thousands of rows, and paging a dropdown
/// would break its "all studios" choice. Projected in the database, so the wide columns are never read.
/// </summary>
public record GetPlatformStudioOptionsQuery : IRequest<List<PlatformStudioOptionResponse>>;

/// <summary>
/// The query takes no input, so there is nothing to reject; the validator exists so the endpoint has
/// one like every other (CLAUDE.md), and is the place to add rules if a filter is ever added.
/// </summary>
public class GetPlatformStudioOptionsValidator : AbstractValidator<GetPlatformStudioOptionsQuery>;

public class GetPlatformStudioOptionsHandler(IAppDbContext db)
    : IRequestHandler<GetPlatformStudioOptionsQuery, List<PlatformStudioOptionResponse>>
{
    public async Task<List<PlatformStudioOptionResponse>> Handle(
        GetPlatformStudioOptionsQuery query, CancellationToken ct)
    {
        // Studio carries no global query filter (AppDbContext lists none for it), so this reads every
        // studio, suspended ones included, with no IgnoreQueryFilters(). The endpoint is AdminOnly.
        return await db.Studios
            .AsNoTracking()
            .OrderBy(s => s.Name)
            .ThenBy(s => s.Id)
            .Select(s => new PlatformStudioOptionResponse(s.Id, s.Name, s.IsActive))
            .ToListAsync(ct);
    }
}
