using System.Security.Claims;
using Microsoft.AspNetCore.SignalR;
using NSubstitute;

namespace Pena_e_Arte.UnitTests.Helpers;

internal static class FakeHubCallerContext
{
    public static HubCallerContext Build(string connectionId, Guid? tenantId, string? role, Guid? userId = null) =>
        Build(connectionId, tenantId, role is null ? [] : [role], userId);

    public static HubCallerContext Build(string connectionId, Guid? tenantId, string[] roles, Guid? userId = null)
    {
        HubCallerContext context = Substitute.For<HubCallerContext>();
        context.User.Returns(Principal(tenantId, roles, userId));
        context.ConnectionId.Returns(connectionId);
        return context;
    }

    public static ClaimsPrincipal Principal(Guid? tenantId, string[] roles, Guid? userId = null)
    {
        List<Claim> claims = [];
        if (userId is not null) claims.Add(new Claim(ClaimTypes.NameIdentifier, userId.Value.ToString()));
        if (tenantId is not null) claims.Add(new Claim("tenant_id", tenantId.Value.ToString()));
        claims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
    }
}
