using System.Security.Claims;
using FluentAssertions;
using Pena_e_Arte.Infrastructure.Hubs;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Infrastructure.Hubs;

/// <summary>
/// The role rule for a studio's realtime groups: only staff of the studio (and admins) receive event
/// payloads; a client of the studio gets signals only; everyone else gets nothing.
/// </summary>
public class StudioGroupsTests
{
    private static readonly Guid Studio = Guid.NewGuid();
    private static readonly Guid OtherStudio = Guid.NewGuid();

    [Theory]
    [InlineData("owner")]
    [InlineData("artist")]
    [InlineData("Owner")]
    [InlineData("ARTIST")]
    public void StaffOfTheStudio_AreStaff(string role)
    {
        ClaimsPrincipal user = FakeHubCallerContext.Principal(Studio, [role]);

        StudioGroups.ResolveAudience(user, Studio).Should().Be(StudioAudience.Staff);
    }

    [Theory]
    [InlineData("owner")]
    [InlineData("artist")]
    [InlineData("client")]
    public void AMemberOfAnotherStudio_IsRefused(string role)
    {
        ClaimsPrincipal user = FakeHubCallerContext.Principal(OtherStudio, [role]);

        StudioGroups.ResolveAudience(user, Studio).Should().Be(StudioAudience.None);
    }

    [Fact]
    public void AClientOfTheStudio_IsAClient_NeverStaff()
    {
        ClaimsPrincipal user = FakeHubCallerContext.Principal(Studio, ["client"]);

        StudioGroups.ResolveAudience(user, Studio).Should().Be(StudioAudience.Client);
    }

    [Fact]
    public void AnAdmin_IsStaffOfAnyStudio_WithNoTenantOfTheirOwn()
    {
        ClaimsPrincipal user = FakeHubCallerContext.Principal(tenantId: null, ["admin"]);

        StudioGroups.ResolveAudience(user, Studio).Should().Be(StudioAudience.Staff);
        StudioGroups.ResolveAudience(user, OtherStudio).Should().Be(StudioAudience.Staff);
    }

    [Fact]
    public void AStaffRoleWinsOverClient_WhenAPrincipalHoldsBoth()
    {
        ClaimsPrincipal user = FakeHubCallerContext.Principal(Studio, ["client", "artist"]);

        StudioGroups.ResolveAudience(user, Studio).Should().Be(StudioAudience.Staff);
    }

    /// <summary>
    /// An API key authenticates with the studio's tenant_id and no role (ApiKeyAuthenticationHandler).
    /// It must not be able to listen, and neither may a role this rule has never heard of.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("guest")]
    [InlineData("")]
    public void TheStudiosTenantId_WithoutAKnownRole_IsRefused(string? role)
    {
        ClaimsPrincipal user = FakeHubCallerContext.Principal(Studio, role is null ? [] : [role]);

        StudioGroups.ResolveAudience(user, Studio).Should().Be(StudioAudience.None);
    }

    [Theory]
    [InlineData("owner")]
    [InlineData("client")]
    public void NoTenantClaim_IsRefused(string role)
    {
        ClaimsPrincipal user = FakeHubCallerContext.Principal(tenantId: null, [role]);

        StudioGroups.ResolveAudience(user, Studio).Should().Be(StudioAudience.None);
    }

    [Fact]
    public void NoPrincipal_OrAnEmptyStudioId_IsRefused()
    {
        StudioGroups.ResolveAudience(null, Studio).Should().Be(StudioAudience.None);

        // A principal whose tenant_id is missing parses to Guid.Empty; asking for Guid.Empty must not match it.
        ClaimsPrincipal noTenant = FakeHubCallerContext.Principal(tenantId: null, ["owner"]);
        StudioGroups.ResolveAudience(noTenant, Guid.Empty).Should().Be(StudioAudience.None);
        ClaimsPrincipal admin = FakeHubCallerContext.Principal(tenantId: null, ["admin"]);
        StudioGroups.ResolveAudience(admin, Guid.Empty).Should().Be(StudioAudience.None);
    }

    [Fact]
    public void TheTwoGroups_HaveDifferentNames_AndNeitherIsAPrefixOfTheOther()
    {
        string staff = StudioGroups.Staff(Studio);
        string clients = StudioGroups.ClientSignals(Studio);

        staff.Should().Be($"studio:{Studio}");
        clients.Should().Be($"studio-clients:{Studio}");
        clients.Should().NotStartWith(staff);
        staff.Should().NotStartWith(clients);
    }
}
