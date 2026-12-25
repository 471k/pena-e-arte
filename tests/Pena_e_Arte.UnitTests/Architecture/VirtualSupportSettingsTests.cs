using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace Pena_e_Arte.UnitTests.Architecture;

/// <summary>SUPPORT-ASSISTANT (Phi, 24 Dec 2026): the assistant is on in staging and OFF in production until Phi turns it on
/// after Legal's answer. Two lines in each overlay decide, a third belongs to pictures. Staging also names the model.</summary>
public class VirtualSupportSettingsTests
{
    [Theory]
    [InlineData("production", "Enabled", "false")]
    [InlineData("production", "GuestEnabled", "false")]
    [InlineData("production", "ScreenshotsEnabled", "true")]
    [InlineData("staging", "Enabled", "true")]
    [InlineData("staging", "GuestEnabled", "true")]
    [InlineData("staging", "ScreenshotsEnabled", "true")]
    [InlineData("staging", "Model", "claude-sonnet-5-6")]
    public void EachEnvironment_SaysWhatIsOn(string environment, string setting, string expected)
    {
        string overlay = Read("k8s", "overlays", environment, "api-config-patch.yaml");
        Regex.Matches(overlay, $@"^\s{{2}}VirtualSupport__{setting}:\s*""([^""]*)""", RegexOptions.Multiline)
            .Should().ContainSingle().Which.Groups[1].Value.Should().Be(expected);
        overlay.Should().NotContain("VirtualSupport__ApiKey", "the key comes from the secret");
    }

    /// <summary>Which model production uses is Phi's decision, together with turning the assistant on.</summary>
    [Fact]
    public void Production_NamesNoModel_SoItKeepsTheOneInCode() =>
        Read("k8s", "overlays", "production", "api-config-patch.yaml").Should().NotContain("VirtualSupport__Model");

    [Fact]
    public void EachEnvironment_HasItsOwnKey_FromTheGitHubSecrets()
    {
        string cd = Read(".github", "workflows", "cd.yml");
        Regex.Matches(cd, "VirtualSupport__ApiKey=").Should().HaveCount(2);
        SecretStepOf("STAGING_DB_CONNECTION_STRING").Should().Contain("VirtualSupport__ApiKey=\"${{ secrets.STAGING_VIRTUAL_SUPPORT_API_KEY }}\"");
        SecretStepOf("PROD_DB_CONNECTION_STRING").Should().Contain("VirtualSupport__ApiKey=\"${{ secrets.VIRTUAL_SUPPORT_API_KEY }}\"");

        // From the connection string to the end of that command.
        string SecretStepOf(string start)
        {
            int at = cd.IndexOf(start, StringComparison.Ordinal);
            at.Should().BePositive();
            return cd[at..cd.IndexOf("kubectl apply", at, StringComparison.Ordinal)];
        }
    }

    [Fact]
    public void TheApiImage_HasTheArticles() =>
        Regex.IsMatch(Read("Pena_e_Arte.API", "Dockerfile"), @"COPY support-kb/ support-kb/[\s\S]*dotnet publish").Should().BeTrue();

    private static string Read(params string[] path) => File.ReadAllText(Path.Combine([FindRepoRoot(), .. path]));

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Pena_e_Arte.Application")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found.");
    }
}
