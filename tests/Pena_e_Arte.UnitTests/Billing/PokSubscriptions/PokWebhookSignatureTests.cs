using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Pena_e_Arte.Application.Billing.PokSubscriptions;

namespace Pena_e_Arte.UnitTests.Billing.PokSubscriptions;

public class PokWebhookSignatureTests
{
    private const string Secret = "test-plan-webhook-secret";
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);
    private static readonly byte[] Body = Encoding.UTF8.GetBytes(
        """{"id":"evt-1","type":"subscription.charged","data":{"subscription":{"id":"sub-1","planId":"plan-1"}}}""");

    /// <summary>The reference computation, written out independently of the code under test (POK docs: HMAC-SHA256
    /// of "&lt;t&gt;.&lt;raw body&gt;" with the plan secret, hex).</summary>
    private static string Sign(long t, byte[] body, string secret = Secret)
    {
        byte[] message = [.. Encoding.ASCII.GetBytes($"{t}."), .. body];
        return Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), message));
    }

    private static long T(DateTimeOffset at) => at.ToUnixTimeSeconds();

    [Fact]
    public void Valid_signature_over_the_exact_body_is_accepted()
    {
        long t = T(Now);
        PokWebhookSignature.IsValid(Body, $"t={t},v1={Sign(t, Body)}", Secret, Now).Should().BeTrue();
    }

    [Fact]
    public void Uppercase_hex_and_spaces_around_parts_are_accepted()
    {
        long t = T(Now);
        PokWebhookSignature.IsValid(Body, $"t={t}, v1={Sign(t, Body).ToUpperInvariant()}", Secret, Now).Should().BeTrue();
    }

    [Fact]
    public void Another_secret_is_refused()
    {
        long t = T(Now);
        PokWebhookSignature.IsValid(Body, $"t={t},v1={Sign(t, Body, "other-secret")}", Secret, Now).Should().BeFalse();
    }

    [Fact]
    public void A_changed_body_is_refused_even_if_it_means_the_same_json()
    {
        long t = T(Now);
        string header = $"t={t},v1={Sign(t, Body)}";
        byte[] reserialised = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(Body).Replace(",", ", "));
        PokWebhookSignature.IsValid(reserialised, header, Secret, Now).Should().BeFalse();
    }

    [Fact]
    public void A_signature_for_another_timestamp_is_refused()
    {
        long t = T(Now);
        PokWebhookSignature.IsValid(Body, $"t={t + 1},v1={Sign(t, Body)}", Secret, Now).Should().BeFalse();
    }

    [Theory]
    [InlineData(-301)]
    [InlineData(301)]
    public void A_timestamp_more_than_five_minutes_away_is_refused(int offsetSeconds)
    {
        long t = T(Now.AddSeconds(offsetSeconds));
        PokWebhookSignature.IsValid(Body, $"t={t},v1={Sign(t, Body)}", Secret, Now).Should().BeFalse();
    }

    [Theory]
    [InlineData(-299)]
    [InlineData(299)]
    public void A_timestamp_within_five_minutes_is_accepted(int offsetSeconds)
    {
        long t = T(Now.AddSeconds(offsetSeconds));
        PokWebhookSignature.IsValid(Body, $"t={t},v1={Sign(t, Body)}", Secret, Now).Should().BeTrue();
    }

    [Fact]
    public void Any_matching_v1_among_several_is_accepted()
    {
        long t = T(Now);
        string header = $"t={t},v1={Sign(t, Body, "old-secret")},v1={Sign(t, Body)}";
        PokWebhookSignature.IsValid(Body, header, Secret, Now).Should().BeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("v1=abc")]
    [InlineData("t=1764756000")]
    [InlineData("t=abc,v1=abc")]
    [InlineData("garbage")]
    public void Missing_or_malformed_headers_are_refused(string? header)
    {
        PokWebhookSignature.IsValid(Body, header, Secret, Now).Should().BeFalse();
    }

    [Fact]
    public void An_empty_secret_never_verifies()
    {
        long t = T(Now);
        PokWebhookSignature.IsValid(Body, $"t={t},v1={Sign(t, Body, "")}", "", Now).Should().BeFalse();
    }
}
