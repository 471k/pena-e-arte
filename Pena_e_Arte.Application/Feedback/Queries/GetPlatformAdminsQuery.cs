using MediatR;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Feedback.Queries;

/// <summary>Whom a request can be assigned to: every platform admin, by name.</summary>
public record GetPlatformAdminsQuery : IRequest<List<PlatformAdminResponse>>;

public class GetPlatformAdminsHandler(IIdentityService identity) : IRequestHandler<GetPlatformAdminsQuery, List<PlatformAdminResponse>>
{
    public async Task<List<PlatformAdminResponse>> Handle(GetPlatformAdminsQuery query, CancellationToken ct)
    {
        IReadOnlyList<Guid> ids = await identity.GetUserIdsInRoleAsync("admin", ct);
        IReadOnlyDictionary<Guid, string?> names = await identity.GetAccountGivenNamesAsync(ids, ct);
        List<PlatformAdminResponse> admins = [];
        foreach (Guid id in ids)
        {
            // An admin made at the first start has no name; their address tells them apart, and only admins see this list.
            string? name = names.GetValueOrDefault(id);
            if (string.IsNullOrWhiteSpace(name)) name = await identity.GetUserEmailAsync(id, ct);
            admins.Add(new PlatformAdminResponse(id, name ?? "Admin"));
        }
        return admins.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
