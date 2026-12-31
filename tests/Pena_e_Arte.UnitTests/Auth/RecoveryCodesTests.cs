using FluentAssertions;
using Pena_e_Arte.Domain.Services;

namespace Pena_e_Arte.UnitTests.Auth;

public class RecoveryCodesTests
{
    private static readonly Guid Account = Guid.NewGuid();

    [Fact]
    public void NewCodes_AreTenDifferentOnes_InFourGroupsWithoutLettersThatReadLikeDigits()
    {
        IReadOnlyList<string> codes = RecoveryCodes.New(TwoStepRules.RecoveryCodeCount);

        codes.Should().HaveCount(10).And.OnlyHaveUniqueItems();
        codes.Should().AllSatisfy(c => c.Should().MatchRegex("^[0-9A-HJKMNP-TV-Z]{4}(-[0-9A-HJKMNP-TV-Z]{4}){3}$"));
        codes.Should().NotIntersectWith(RecoveryCodes.New(TwoStepRules.RecoveryCodeCount));
    }

    [Theory]
    [InlineData("4F7K-9QXM-2B6T-HW30")]
    [InlineData("4f7k9qxm2b6thw30")]
    [InlineData(" 4F7K 9QXM 2B6T HW3O ")]
    public void ACode_IsReadAsPeopleTypeIt(string typed) =>
        RecoveryCodes.Hash(Account, typed).Should().Be(RecoveryCodes.Hash(Account, "4F7K-9QXM-2B6T-HW30"));

    [Fact]
    public void I_and_L_AreReadAsOne() =>
        RecoveryCodes.Hash(Account, "IL11-0000-0000-0000").Should().Be(RecoveryCodes.Hash(Account, "1111-0000-0000-0000"));

    [Fact]
    public void TheSameCode_IsStoredDifferentlyForAnotherAccount_AndNeverAsItself()
    {
        string code = RecoveryCodes.New(1)[0];

        RecoveryCodes.Hash(Account, code).Should().NotBe(RecoveryCodes.Hash(Guid.NewGuid(), code));
        RecoveryCodes.Hash(Account, code).Should().MatchRegex("^[0-9a-f]{64}$").And.NotContain(code).And.NotContain(RecoveryCodes.Tidy(code));
    }
}
