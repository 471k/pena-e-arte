using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Pena_e_Arte.Infrastructure.Persistence.Seed;
using Xunit;

namespace Pena_e_Arte.UnitTests.Infrastructure;

/// <summary>
/// STAGING-TEST-ADMIN (D4): StagingTestAdminSeeder refuses to start when it is switched on outside staging. Both
/// clusters' pods run as "Production", so the guard is staging's own base URL and JWT issuer, not the environment name.
/// The account's behaviour (create, rotate, lock) is in the integration tests, against real Identity.
/// </summary>
public class StagingTestAdminSeederGuardTests
{
    private const string FixturePassword = "Fixture!Password1";

    private static IConfiguration Config(
        bool enabled = true,
        string? baseUrl = StagingTestAdminSeeder.StagingBaseUrl,
        string? issuer = StagingTestAdminSeeder.StagingIssuer,
        string? email = "delivered+staging-test-admin@resend.dev",
        string? bootstrapEmail = null) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["StagingTestAdmin:Enabled"] = enabled ? "true" : "false",
            ["StagingTestAdmin:Email"] = email,
            ["StagingTestAdmin:Password"] = FixturePassword,
            ["App:BaseUrl"] = baseUrl,
            ["Jwt:Issuer"] = issuer,
            ["Bootstrap:AdminEmail"] = bootstrapEmail,
        }).Build();

    private static Action Guard(IConfiguration config) =>
        () => StagingTestAdminSeeder.EnsureStagingOnly(StagingTestAdminSeeder.Read(config), config);

    [Fact]
    public void Staging_base_url_and_issuer_pass() => Guard(Config()).Should().NotThrow();

    [Fact]
    public void A_trailing_slash_on_the_base_url_still_passes() =>
        Guard(Config(baseUrl: "https://staging.tattooos.co/")).Should().NotThrow();

    [Theory]
    [InlineData("https://app.tattooos.co", "tattoos-staging")]
    [InlineData("https://tattooos.co", "tattoos-staging")]
    [InlineData("https://staging.tattooos.co", "tattoos-prod")]
    [InlineData("http://localhost:5173", "tattoos-staging")]
    [InlineData(null, "tattoos-staging")]
    [InlineData("https://staging.tattooos.co", null)]
    public void Switched_on_anywhere_but_staging_throws(string? baseUrl, string? issuer) =>
        Guard(Config(baseUrl: baseUrl, issuer: issuer)).Should().Throw<InvalidOperationException>()
            .WithMessage("*outside staging*");

    [Fact]
    public void Switched_off_is_a_no_op_even_on_production() =>
        Guard(Config(enabled: false, baseUrl: "https://app.tattooos.co", issuer: "tattoos-prod")).Should().NotThrow();

    [Fact]
    public void Switched_on_without_an_email_throws() =>
        Guard(Config(email: " ")).Should().Throw<InvalidOperationException>().WithMessage("*Email is empty*");

    [Fact]
    public void The_bootstrapped_admins_email_is_refused() =>
        Guard(Config(email: "Owner@Example.test", bootstrapEmail: "owner@example.test"))
            .Should().Throw<InvalidOperationException>().WithMessage("*bootstrapped admin*");

    [Fact]
    public void Settings_never_print_the_password_or_the_email()
    {
        string printed = StagingTestAdminSeeder.Read(Config()).ToString();

        printed.Should().NotContain(FixturePassword).And.NotContain("resend.dev");
    }

    [Fact]
    public void Guard_messages_never_carry_the_password_or_the_email()
    {
        Exception? thrown = Record.Exception(Guard(Config(baseUrl: "https://app.tattooos.co")));

        thrown.Should().NotBeNull();
        thrown!.Message.Should().NotContain(FixturePassword).And.NotContain("resend.dev");
    }
}
