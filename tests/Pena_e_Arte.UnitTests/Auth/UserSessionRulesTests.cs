using System.Net;
using FluentAssertions;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Services;

namespace Pena_e_Arte.UnitTests.Auth;

/// <summary>PB3: the refresh token's shape and check, the device label and the address prefix.</summary>
public class UserSessionRulesTests
{
    // ── Token ──────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void AToken_IsTheSessionIdAndARandomPart_AndParsesBack()
    {
        Guid sessionId = Guid.NewGuid();
        string random = RefreshTokens.NewRandomPart();

        string token = RefreshTokens.Format(sessionId, random);

        RefreshTokens.TryParse(token, out Guid parsedId, out string? parsedRandom).Should().BeTrue();
        parsedId.Should().Be(sessionId);
        parsedRandom.Should().Be(random);
    }

    [Fact]
    public void TheRandomPart_Is256Bits_AndNeverRepeats()
    {
        HashSet<string> seen = [];
        for (int i = 0; i < 200; i++)
        {
            string random = RefreshTokens.NewRandomPart();
            Convert.FromBase64String(random).Should().HaveCount(32);
            seen.Add(random).Should().BeTrue();
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("no-dot")]
    [InlineData(".")]
    [InlineData(".abc")]
    [InlineData("not-a-guid.abc")]
    [InlineData("3f2504e0-4f89-11d3-9a0c-0305e82c3301.")]
    public void AMalformedToken_DoesNotParse(string? token) =>
        RefreshTokens.TryParse(token, out _, out _).Should().BeFalse();

    [Fact]
    public void TheHash_IsSha256InBase64_AndFitsItsColumn()
    {
        string hash = RefreshTokens.Hash("abc");

        // SHA-256("abc"), the standard test vector.
        hash.Should().Be("ungWv48Bz+pBQUDeXa4iI7ADYaOWF3qctBD/YfIAFa0=");
        hash.Length.Should().BeLessThanOrEqualTo(64);
    }

    [Fact]
    public void Matches_OnlyTheTokenWhoseHashIsStored()
    {
        string random = RefreshTokens.NewRandomPart();
        string stored = RefreshTokens.Hash(random);

        RefreshTokens.Matches(stored, random).Should().BeTrue();
        RefreshTokens.Matches(stored, RefreshTokens.NewRandomPart()).Should().BeFalse();
        RefreshTokens.Matches(stored, stored).Should().BeFalse("the hash itself is not a token");
        RefreshTokens.Matches(null, random).Should().BeFalse();
        RefreshTokens.Matches("", random).Should().BeFalse();
    }

    [Fact]
    public void SameToken_ComparesTheOldSingleTokenWhole()
    {
        RefreshTokens.SameToken("user.abc", "user.abc").Should().BeTrue();
        RefreshTokens.SameToken("user.abc", "user.abd").Should().BeFalse();
        RefreshTokens.SameToken("user.abc", "user.abcd").Should().BeFalse();
        RefreshTokens.SameToken(null, "user.abc").Should().BeFalse();
        RefreshTokens.SameToken("", "").Should().BeFalse("no stored token matches nothing");
    }

    /// <summary>
    /// The brief asks that the comparison be constant-time. Timing can't be asserted in a unit test, so the source
    /// is: both comparisons go through <c>CryptographicOperations.FixedTimeEquals</c>, and neither the token rules
    /// nor the service that uses them compares a token or hash with <c>==</c>.
    /// </summary>
    [Fact]
    public void TokenComparisons_AreConstantTime_InSource()
    {
        string root = FindRepoRoot();
        string rules = File.ReadAllText(Path.Combine(root, "Pena_e_Arte.Domain", "Services", "RefreshTokens.cs"));
        string service = File.ReadAllText(Path.Combine(root, "Pena_e_Arte.Infrastructure", "Services", "IdentityService.cs"));

        System.Text.RegularExpressions.Regex.Matches(rules, @"CryptographicOperations\.FixedTimeEquals\(").Count
            .Should().Be(2, "Matches and SameToken");
        service.Should().NotContain("stored != refreshToken").And.NotContain("stored == refreshToken");
        service.Should().Contain("RefreshTokens.Matches(session.TokenHash, randomPart)");
        service.Should().Contain("RefreshTokens.SameToken(stored, refreshToken)");
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Pena_e_Arte.Application")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found.");
    }

    // ── Session ────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void ASession_IsLive_UntilItExpiresOrIsRevoked()
    {
        DateTime now = new(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc);

        new UserSession { ExpiresAt = now.AddSeconds(1) }.IsLive(now).Should().BeTrue();
        new UserSession { ExpiresAt = now }.IsLive(now).Should().BeFalse("the period has ended at its last instant");
        new UserSession { ExpiresAt = now.AddDays(1), RevokedAt = now.AddDays(-1) }.IsLive(now).Should().BeFalse();
    }

    // ── Device label ───────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Chrome", "Windows", "Chrome on Windows")]
    [InlineData("Safari", null, "Safari")]
    [InlineData(null, "Android", "Android")]
    [InlineData("  ", "", "Unknown device")]
    [InlineData(null, null, "Unknown device")]
    [InlineData(" Firefox ", " Linux ", "Firefox on Linux")]
    public void TheLabel_IsBrowserAndSystem(string? browser, string? os, string expected) =>
        SessionDevice.Label(browser, os).Should().Be(expected);

    [Fact]
    public void ALongLabel_IsCutToItsColumn()
    {
        string label = SessionDevice.Label(new string('b', 60), new string('o', 60));

        label.Should().HaveLength(SessionDevice.MaxLabelLength);
    }

    // ── Address prefix ─────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("203.0.113.57", "203.0")]
    [InlineData("10.20.30.40", "10.20")]
    [InlineData("::ffff:203.0.113.57", "203.0")]
    [InlineData("2001:db8:85a3:8d3:1319:8a2e:370:7348", "2001:db8:85a3")]
    [InlineData("2001:0db8:0000:0000:0000:0000:0000:0001", "2001:db8:0")]
    [InlineData("::1", "0:0:0")]
    public void ThePrefix_IsTwoIPv4OctetsOrThreeIPv6Groups(string address, string expected) =>
        SessionDevice.IpPrefix(IPAddress.Parse(address)).Should().Be(expected);

    [Fact]
    public void ThePrefix_NeverHoldsTheWholeAddress_AndFitsItsColumn()
    {
        SessionDevice.IpPrefix(null).Should().BeNull();
        foreach (string address in new[] { "203.0.113.57", "255.255.255.255", "ffff:ffff:ffff:ffff:ffff:ffff:ffff:ffff" })
        {
            string prefix = SessionDevice.IpPrefix(IPAddress.Parse(address))!;
            prefix.Length.Should().BeLessThanOrEqualTo(16);
            address.Should().NotBe(prefix);
            address.Should().StartWith(prefix);
        }
    }
}
