using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pena_e_Arte.Application.Legal;
using Pena_e_Arte.Infrastructure.Services.Legal;

namespace Pena_e_Arte.UnitTests.Legal;

// PRIVACY-NOTICE §5.2: switched off without a date, and no start on a value that can't be meant.
public class PolicyNoticeSettingsTests
{
    private static ServiceProvider Services(params (string Key, string Value)[] values) =>
        new ServiceCollection()
            .AddPolicyNotice(new ConfigurationBuilder()
                .AddInMemoryCollection(values.ToDictionary(v => $"PolicyNotice:{v.Key}", v => (string?)v.Value)).Build())
            .BuildServiceProvider();

    private static Action Starting(params (string Key, string Value)[] values) =>
        () => PolicyNoticeStartupCheck.Ensure(Services(values));

    [Fact]
    public void WithoutTheSection_ItIsOff_AtFortyADayAndUnderSixtyInAll()
    {
        IPolicyNoticeSettings settings = Services().GetRequiredService<IPolicyNoticeSettings>();

        settings.EffectiveDate.Should().BeNull();
        settings.EmailsEnabled.Should().BeFalse();
        settings.MaxEmailsPerDay.Should().Be(40);
        settings.PlatformDailyCeiling.Should().Be(60);
        Starting().Should().NotThrow();
    }

    [Fact]
    public void ReadsTheValuesOfStepB()
    {
        IPolicyNoticeSettings settings = Services(
                ("EffectiveDate", "2027-01-20"), ("EmailsEnabled", "true"), ("MaxEmailsPerDay", "500"), ("PlatformDailyCeiling", "0"))
            .GetRequiredService<IPolicyNoticeSettings>();

        settings.EffectiveDate.Should().Be(new DateOnly(2027, 1, 20));
        settings.EmailsEnabled.Should().BeTrue();
        settings.MaxEmailsPerDay.Should().Be(500);
        settings.PlatformDailyCeiling.Should().Be(0);
    }

    [Theory]
    [InlineData("20.01.2027")]
    [InlineData("2027-1-20")]
    [InlineData("2027-01-32")]
    [InlineData("2027-01-20T00:00:00Z")]
    [InlineData("soon")]
    public void ADateThatIsNoDate_DoesNotStart(string date) =>
        Starting(("EffectiveDate", date)).Should().Throw<InvalidOperationException>().WithMessage("*yyyy-MM-dd*");

    [Theory]
    [InlineData("EmailsEnabled", "true")]
    [InlineData("MaxEmailsPerDay", "-1")]
    [InlineData("MaxEmailsPerDay", "0")]
    [InlineData("PlatformDailyCeiling", "-1")]
    public void EmailsWithoutADate_AndImpossibleNumbers_DoNotStart(string key, string value) =>
        Starting((key, value)).Should().Throw<InvalidOperationException>().WithMessage($"*PolicyNotice:{key}*");

    [Theory]
    [InlineData("2020-01-01")] // a restart after the change day has to work
    [InlineData("2099-01-01")]
    [InlineData("")]
    public void ADateThatIsPast_OrNone_Starts(string date) => Starting(("EffectiveDate", date)).Should().NotThrow();
}
