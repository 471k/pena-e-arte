using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Services.Marketing;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Marketing;

public class ClientPreferenceLinkTokensTests
{
    private const string JwtKey = "unit-test-jwt-signing-key-at-least-32-bytes-long!!";
    private static readonly DateTimeOffset IssuedAt = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);
    private const string Base64UrlAlphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";

    private readonly Guid _clientId = Guid.NewGuid();
    private readonly Guid _studioId = Guid.NewGuid();

    private static ClientPreferenceLinkTokens Tokens(DateTimeOffset now, string jwtKey = JwtKey) =>
        new(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:SecretKey"] = jwtKey })
            .Build(), new FixedTimeProvider(now));

    [Fact]
    public void RoundTrip_GivesBackTheClientAndStudio()
    {
        string token = Tokens(IssuedAt).Issue(_clientId, _studioId);

        ClientPreferenceLinkCheck check = Tokens(IssuedAt.AddDays(1)).Read(token);

        check.Status.Should().Be(ClientPreferenceLinkStatus.Valid);
        check.ClientId.Should().Be(_clientId);
        check.StudioId.Should().Be(_studioId);
        check.ExpiresAt.Should().Be(IssuedAt.AddDays(90));
    }

    [Fact]
    public void Token_IsUrlSafe()
    {
        string token = Tokens(IssuedAt).Issue(_clientId, _studioId);

        token.Should().MatchRegex("^[A-Za-z0-9_-]+\\.[A-Za-z0-9_-]+$");
        token.Length.Should().BeLessThan(256);
    }

    [Fact]
    public void Expiry_Is90Days_ThenTheIdsAreStillAuthenticButTheLinkIsExpired()
    {
        string token = Tokens(IssuedAt).Issue(_clientId, _studioId);

        Tokens(IssuedAt.AddDays(90).AddSeconds(-1)).Read(token).Status.Should().Be(ClientPreferenceLinkStatus.Valid);

        ClientPreferenceLinkCheck expired = Tokens(IssuedAt.AddDays(90)).Read(token);
        expired.Status.Should().Be(ClientPreferenceLinkStatus.Expired);
        expired.ClientId.Should().Be(_clientId);
        expired.StudioId.Should().Be(_studioId);
    }

    [Fact]
    public void AnySingleCharacterChanged_IsInvalid()
    {
        ClientPreferenceLinkTokens tokens = Tokens(IssuedAt);
        string token = tokens.Issue(_clientId, _studioId);

        for (int i = 0; i < token.Length; i++)
        {
            char replacement = Base64UrlAlphabet.First(c => c != token[i]);
            string tampered = string.Concat(token.AsSpan(0, i), replacement.ToString(), token.AsSpan(i + 1));

            tokens.Read(tampered).Status.Should().Be(ClientPreferenceLinkStatus.Invalid, "character {0} was changed", i);
        }
    }

    [Fact]
    public void AnyByteOfThePayloadOrTheSignatureFlipped_IsInvalid()
    {
        ClientPreferenceLinkTokens tokens = Tokens(IssuedAt);
        string[] halves = tokens.Issue(_clientId, _studioId).Split('.');
        byte[] payload = Base64Url.DecodeFromChars(halves[0]);
        byte[] signature = Base64Url.DecodeFromChars(halves[1]);

        for (int i = 0; i < payload.Length; i++)
        {
            byte[] changed = (byte[])payload.Clone();
            changed[i] ^= 0x01;
            tokens.Read($"{Base64Url.EncodeToString(changed)}.{halves[1]}").Status
                .Should().Be(ClientPreferenceLinkStatus.Invalid, "payload byte {0} was flipped", i);
        }

        for (int i = 0; i < signature.Length; i++)
        {
            byte[] changed = (byte[])signature.Clone();
            changed[i] ^= 0x80;
            tokens.Read($"{halves[0]}.{Base64Url.EncodeToString(changed)}").Status
                .Should().Be(ClientPreferenceLinkStatus.Invalid, "signature byte {0} was flipped", i);
        }
    }

    [Fact]
    public void PayloadSwappedToAnotherClient_KeepingTheSignature_IsInvalid()
    {
        ClientPreferenceLinkTokens tokens = Tokens(IssuedAt);
        string[] halves = tokens.Issue(_clientId, _studioId).Split('.');
        string payload = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(halves[0]));
        string forged = payload.Replace(_clientId.ToString("N"), Guid.NewGuid().ToString("N"));

        tokens.Read($"{Base64Url.EncodeToString(Encoding.UTF8.GetBytes(forged))}.{halves[1]}").Status
            .Should().Be(ClientPreferenceLinkStatus.Invalid);
    }

    [Fact]
    public void SignedWithAnotherJwtKey_IsInvalid()
    {
        string token = Tokens(IssuedAt, "a-different-jwt-signing-key-also-32-bytes-long!!!").Issue(_clientId, _studioId);

        Tokens(IssuedAt).Read(token).Status.Should().Be(ClientPreferenceLinkStatus.Invalid);
    }

    [Fact]
    public void TheKey_IsDerivedWithHkdf_NotTheJwtKeyItself()
    {
        string[] halves = Tokens(IssuedAt).Issue(_clientId, _studioId).Split('.');
        byte[] payload = Base64Url.DecodeFromChars(halves[0]);

        byte[] withRawJwtKey = HMACSHA256.HashData(Encoding.UTF8.GetBytes(JwtKey), payload);
        byte[] derived = HKDF.DeriveKey(
            HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(JwtKey), 32, [],
            Encoding.UTF8.GetBytes("client-preferences-link-v1"));
        byte[] withDerivedKey = HMACSHA256.HashData(derived, payload);

        Base64Url.DecodeFromChars(halves[1]).Should().Equal(withDerivedKey);
        withDerivedKey.Should().NotEqual(withRawJwtKey);
        Tokens(IssuedAt).Read($"{halves[0]}.{Base64Url.EncodeToString(withRawJwtKey)}").Status
            .Should().Be(ClientPreferenceLinkStatus.Invalid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("a.b.c")]
    [InlineData(".")]
    [InlineData("!!!.???")]
    public void Garbage_IsInvalid(string token)
    {
        ClientPreferenceLinkCheck check = Tokens(IssuedAt).Read(token);

        check.Status.Should().Be(ClientPreferenceLinkStatus.Invalid);
        check.ClientId.Should().BeEmpty();
        check.StudioId.Should().BeEmpty();
    }

    [Fact]
    public void TooLong_IsInvalid()
    {
        Tokens(IssuedAt).Read(new string('A', 600) + "." + new string('B', 43)).Status
            .Should().Be(ClientPreferenceLinkStatus.Invalid);
    }

    [Fact]
    public void NoJwtKeyConfigured_RefusesToStart()
    {
        Func<ClientPreferenceLinkTokens> create = () => Tokens(IssuedAt, "");

        create.Should().Throw<InvalidOperationException>().WithMessage("*Jwt:SecretKey*");
    }
}
