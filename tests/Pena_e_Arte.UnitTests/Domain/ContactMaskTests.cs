using FluentAssertions;
using Pena_e_Arte.Domain.Services;

namespace Pena_e_Arte.UnitTests.Services;

// PB4: the quick search shows a client's contact details shortened.
public class ContactMaskTests
{
    [Theory]
    [InlineData("+355 69 123 4567", "4567")]
    [InlineData("069-123-4567", "4567")]
    [InlineData("1234", "1234")]
    public void PhoneLast4_IsTheLastFourDigits(string phone, string expected) =>
        ContactMask.PhoneLast4(phone).Should().Be(expected);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("123")]
    [InlineData("call me")]
    public void PhoneLast4_IsNull_WhenThereAreNotFourDigits(string? phone) =>
        ContactMask.PhoneLast4(phone).Should().BeNull();

    [Theory]
    [InlineData("ana.kola@example.com", "a\u2022\u2022\u2022@example.com")]
    [InlineData("  b@studio.al ", "b\u2022\u2022\u2022@studio.al")]
    public void Email_KeepsTheFirstCharacterAndTheDomain(string email, string expected) =>
        ContactMask.Email(email).Should().Be(expected);

    [Fact]
    public void Email_NeverShowsTheNameBeforeTheAt()
    {
        string masked = ContactMask.Email("ana.kola@example.com");

        masked.Should().NotContain("ana").And.NotContain("kola");
    }

    [Theory]
    [InlineData("not-an-address")]
    [InlineData("@example.com")]
    [InlineData("ana@")]
    public void Email_ShowsNothingOfAValueThatIsNotAnAddress(string value) =>
        ContactMask.Email(value).Should().Be("\u2022\u2022\u2022");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Email_IsEmpty_WhenThereIsNone(string? value) =>
        ContactMask.Email(value).Should().BeEmpty();
}
