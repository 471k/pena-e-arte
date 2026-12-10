using System.Security.Claims;
using FluentAssertions;
using Pena_e_Arte.Infrastructure.Hubs;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Infrastructure.Hubs;

/// <summary>
/// The role rule for a studio's realtime groups: the owner of the studio (and admins) receive every
/// payload; an artist of the studio is in the artists' group; a client of the studio gets signals only;
/// everyone else gets nothing.
/// </summary>
public class StudioGroupsTests
{
    private static readonly Guid Studio = Guid.NewGuid();
    private static readonly Guid OtherStudio = Guid.NewGuid();

    [Theory]
    [InlineData("owner")]
    [InlineData("Owner")]
    public void TheOwnerOfTheStudio_IsAnOwner(string role)
    {
        ClaimsPrincipal user = FakeHubCallerContext.Principal(Studio, [role]);

        StudioGroups.ResolveAudience(user, Studio).Should().Be(StudioAudience.Owner);
    }

    /// <summary>
    /// The 8 December 2026 split: an artist is no longer in the owner's audience, which receives every
    /// notification row of the studio.
    /// </summary>
    [Theory]
    [InlineData("artist")]
    [InlineData("ARTIST")]
    public void AnArtistOfTheStudio_IsAnArtist_NeverAnOwner(string role)
    {
        ClaimsPrincipal user = FakeHubCallerContext.Principal(Studio, [role]);

        StudioGroups.ResolveAudience(user, Studio).Should().Be(StudioAudience.Artist);
    }

    /// <summary>
    /// An owner who also works as an artist (Artist.UserId may be the owner's account) signs in with
    /// the owner role. The role claim decides, so they keep every event; an artist profile never
    /// narrows an owner. The order of the claims must not matter.
    /// </summary>
    [Theory]
    [InlineData("owner", "artist")]
    [InlineData("artist", "owner")]
    [InlineData("client", "artist", "owner")]
    public void AnOwnerWhoIsAlsoAnArtist_IsAnOwner(params string[] roles)
    {
        ClaimsPrincipal user = FakeHubCallerContext.Principal(Studio, roles);

        StudioGroups.ResolveAudience(user, Studio).Should().Be(StudioAudience.Owner);
    }

    [Fact]
    public void AnOwnerRoleAlone_IsAnOwner_WhateverArtistProfileTheAccountHas()
    {
        // The token of a dual-role owner carries one role claim: "owner". Nothing else is consulted
        // (no artist lookup, nothing sent by the caller), so the owner's audience is all there is to get.
        ClaimsPrincipal user = FakeHubCallerContext.Principal(Studio, ["owner"], userId: Guid.NewGuid());

        StudioGroups.ResolveAudience(user, Studio).Should().Be(StudioAudience.Owner);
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
    public void AnAdmin_HearsAnyStudioAsItsOwnerDoes_WithNoTenantOfTheirOwn()
    {
        ClaimsPrincipal user = FakeHubCallerContext.Principal(tenantId: null, ["admin"]);

        StudioGroups.ResolveAudience(user, Studio).Should().Be(StudioAudience.Owner);
        StudioGroups.ResolveAudience(user, OtherStudio).Should().Be(StudioAudience.Owner);
    }

    [Fact]
    public void TheArtistRoleWinsOverClient_WhenAPrincipalHoldsBoth()
    {
        ClaimsPrincipal user = FakeHubCallerContext.Principal(Studio, ["client", "artist"]);

        StudioGroups.ResolveAudience(user, Studio).Should().Be(StudioAudience.Artist);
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
    public void TheThreeGroups_HaveDifferentNames_AndNoneIsAPrefixOfAnother()
    {
        string owners = StudioGroups.Owners(Studio);
        string artists = StudioGroups.Artists(Studio);
        string clients = StudioGroups.ClientSignals(Studio);

        // The owners' group keeps its name: connections and API pods of the previous version use it.
        owners.Should().Be($"studio:{Studio}");
        artists.Should().Be($"studio-artists:{Studio}");
        clients.Should().Be($"studio-clients:{Studio}");

        string[] names = [owners, artists, clients];
        names.Should().OnlyHaveUniqueItems();
        foreach (string name in names)
            names.Where(other => other != name).Should().NotContain(other => other.StartsWith(name));
    }
}
