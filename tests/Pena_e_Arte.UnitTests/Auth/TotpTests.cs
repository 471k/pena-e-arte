using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using NSubstitute;
using Pena_e_Arte.Domain.Services;

namespace Pena_e_Arte.UnitTests.Auth;

public class TotpTests
{
    // The key and the times of RFC 6238, appendix B. The RFC prints eight digits; an app shows the last six of them.
    private static readonly byte[] RfcKey = Encoding.ASCII.GetBytes("12345678901234567890");

    [Theory]
    [InlineData(59, "287082")]
    [InlineData(1111111109, "081804")]
    [InlineData(1111111111, "050471")]
    [InlineData(1234567890, "005924")]
    [InlineData(2000000000, "279037")]
    [InlineData(20000000000, "353130")]
    public void TheRfcsOwnExamples_ComeOut(long unixSeconds, string code)
    {
        DateTimeOffset at = DateTimeOffset.FromUnixTimeSeconds(unixSeconds);

        Totp.CodeAt(RfcKey, Totp.StepAt(at)).Should().Be(code);
        Totp.MatchingStep(RfcKey, code, at).Should().Be(unixSeconds / 30);
    }

    [Theory]
    [InlineData(-3, false)]
    [InlineData(-2, true)]
    [InlineData(-1, true)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void ACode_CountsTwoStepsToEitherSide_AndNoFurther(int away, bool counts)
    {
        DateTimeOffset now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_015);
        long step = Totp.StepAt(now) + away;

        Totp.MatchingStep(RfcKey, Totp.CodeAt(RfcKey, step), now).Should().Be(counts ? step : null);
    }

    [Theory]
    [InlineData("")]
    [InlineData("28708")]
    [InlineData("2870822")]
    [InlineData("abcdef")]
    [InlineData("٢٨٧٠٨٢")]
    public void AnythingButTheSixDigits_IsNoCode(string typed) =>
        Totp.MatchingStep(RfcKey, typed, DateTimeOffset.FromUnixTimeSeconds(59)).Should().BeNull();

    [Fact]
    public async Task IdentitysOwnProvider_ReadsTheSameKeyAndTheSameCode()
    {
        byte[] key = Totp.NewKey();
        IdentityUser user = new();
        UserManager<IdentityUser> users = Substitute.For<UserManager<IdentityUser>>(
            Substitute.For<IUserStore<IdentityUser>>(), null, null, null, null, null, null, null, null);
        users.GetAuthenticatorKeyAsync(user).Returns(Totp.Base32(key));

        bool right = await new AuthenticatorTokenProvider<IdentityUser>()
            .ValidateAsync("TwoFactor", Totp.CodeAt(key, Totp.StepAt(DateTimeOffset.UtcNow)), users, user);

        right.Should().BeTrue("the QR code holds what every authenticator app expects");
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("f", "MY")]
    [InlineData("fo", "MZXQ")]
    [InlineData("foo", "MZXW6")]
    [InlineData("foob", "MZXW6YQ")]
    [InlineData("fooba", "MZXW6YTB")]
    [InlineData("foobar", "MZXW6YTBOI")]
    public void Base32_IsTheRfcs_WithoutPadding(string text, string expected) =>
        Totp.Base32(Encoding.ASCII.GetBytes(text)).Should().Be(expected);

    [Fact]
    public void TheAppsAddress_NamesTattooOSAndTheAccount_AndEscapesBoth()
    {
        string address = Totp.AppAddress("TattooOS", "owner+studio@example.com", RfcKey);

        address.Should().Be("otpauth://totp/TattooOS:owner%2Bstudio%40example.com?secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ&issuer=TattooOS&digits=6&period=30");
    }

    [Fact]
    public void ANewKey_HasATwentyBytes_AndIsNeverTheSame()
    {
        Totp.NewKey().Should().HaveCount(20);
        Totp.NewKey().Should().NotEqual(Totp.NewKey());
    }

    [Theory]
    [InlineData("123 456")]
    [InlineData(" 123-456 ")]
    [InlineData("123456")]
    public void ACode_IsReadAsPeopleTypeIt(string typed) => Totp.Tidy(typed).Should().Be("123456");
}
