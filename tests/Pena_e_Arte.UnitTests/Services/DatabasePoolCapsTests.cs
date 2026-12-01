using FluentAssertions;
using MySqlConnector;
using Pena_e_Arte.Infrastructure.Persistence;
using Xunit;

namespace Pena_e_Arte.UnitTests.Services;

public class DatabasePoolCapsTests
{
    private const string SecretConnectionString =
        "Server=db.example;Port=25060;Database=app;User=app;Password=s3cret-pw;SslMode=Required;Maximum Pool Size=50";

    [Fact]
    public void From_WithAnAppCap_ReplacesTheSecretsMaximumPoolSize()
    {
        DatabasePoolCaps caps = DatabasePoolCaps.From(SecretConnectionString, 13);

        caps.AppMaxPoolSize.Should().Be(13);
        new MySqlConnectionStringBuilder(caps.AppConnectionString).MaximumPoolSize.Should().Be(13u);
    }

    [Fact]
    public void From_WithoutAnAppCap_KeepsTheConnectionStringsOwnValue()
    {
        DatabasePoolCaps caps = DatabasePoolCaps.From(SecretConnectionString, null);

        caps.AppMaxPoolSize.Should().Be(50);
        new MySqlConnectionStringBuilder(caps.AppConnectionString).MaximumPoolSize.Should().Be(50u);
    }

    [Theory]
    [InlineData(13)]
    [InlineData(null)]
    [InlineData(200)]
    public void From_GivesHangfireItsOwnCap_WhateverTheAppCapIs(int? appCap)
    {
        DatabasePoolCaps caps = DatabasePoolCaps.From(SecretConnectionString, appCap);

        caps.HangfireMaxPoolSize.Should().Be(DatabasePoolCaps.HangfireMaxPoolSizePerPod);
        new MySqlConnectionStringBuilder(caps.HangfireConnectionString).MaximumPoolSize
            .Should().Be((uint)DatabasePoolCaps.HangfireMaxPoolSizePerPod);
    }

    [Fact]
    public void From_KeepsHangfiresOwnOptions_AndADifferentStringFromTheApp()
    {
        DatabasePoolCaps caps = DatabasePoolCaps.From(SecretConnectionString, 13);
        MySqlConnectionStringBuilder hangfire = new(caps.HangfireConnectionString);

        hangfire.UseXaTransactions.Should().BeFalse();
        hangfire.AllowUserVariables.Should().BeTrue();
        hangfire.Server.Should().Be("db.example");
        hangfire.Database.Should().Be("app");
        hangfire.Password.Should().Be("s3cret-pw");
        caps.HangfireConnectionString.Should().NotBe(caps.AppConnectionString,
            "MySqlConnector keys pools by connection string, so Hangfire's is a separate pool with its own cap");
    }

    [Fact]
    public void From_LowersAMinimumPoolSizeAboveTheNewCap_SoTheStringStaysValid()
    {
        DatabasePoolCaps caps = DatabasePoolCaps.From(SecretConnectionString + ";Minimum Pool Size=30", 13);

        new MySqlConnectionStringBuilder(caps.AppConnectionString).MinimumPoolSize.Should().Be(13u);
        new MySqlConnectionStringBuilder(caps.HangfireConnectionString).MinimumPoolSize
            .Should().BeLessThanOrEqualTo((uint)DatabasePoolCaps.HangfireMaxPoolSizePerPod);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void From_RefusesANonPositiveAppCap(int appCap)
    {
        Action act = () => DatabasePoolCaps.From(SecretConnectionString, appCap);

        act.Should().Throw<InvalidOperationException>().WithMessage("*Database:AppMaxPoolSize*");
    }

    [Fact]
    public void From_ReportsThePinnedWorkerCount()
    {
        DatabasePoolCaps.From(SecretConnectionString, 13).HangfireWorkerCount
            .Should().Be(DatabasePoolCaps.HangfireWorkersPerServer);
    }

    [Fact]
    public void ToString_NeverCarriesTheConnectionStrings()
    {
        string text = DatabasePoolCaps.From(SecretConnectionString, 13).ToString();

        text.Should().NotContain("s3cret-pw").And.NotContain("db.example");
        text.Should().Contain("AppMaxPoolSize = 13");
    }
}
