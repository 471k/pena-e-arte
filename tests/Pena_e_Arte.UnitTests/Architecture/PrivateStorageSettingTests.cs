using System.Text.RegularExpressions;
using FluentAssertions;
using Pena_e_Arte.Application.Files;

namespace Pena_e_Arte.UnitTests.Architecture;

/// <summary>
/// RUN10: the private bucket and the list of kinds still public are hand-written lines in the two overlays. A typo
/// there would send a kind of file to the wrong bucket, or stop uploads, with nothing else to catch it.
/// </summary>
public class PrivateStorageSettingTests
{
    private static readonly string[] KnownFolders =
        ["clients", "appointments", "conduct-reports", "consent", "designs", "feedback", "reports"];

    [Theory]
    [InlineData("production", "pena-e-arte-prod-private")]
    [InlineData("staging", "pena-e-arte-staging-private")]
    public void EachOverlayNamesItsOwnPrivateBucket_AndOnlyKnownFolders(string overlay, string bucket)
    {
        Read(overlay, "PrivateBucketName").Should().Be(bucket);

        string[] stillPublic = Read(overlay, "StillPublicFolders").Split(',', StringSplitOptions.RemoveEmptyEntries);
        stillPublic.Should().OnlyHaveUniqueItems().And.BeSubsetOf(KnownFolders);
        stillPublic.Should().NotContain(StorageFolders.Portfolio);
    }

    /// <summary>A kind is switched on staging first, so production never has a private kind staging lacks.</summary>
    [Fact]
    public void ProductionNeverMovesAKindBeforeStaging()
    {
        Read("staging", "StillPublicFolders").Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Should().BeSubsetOf(Read("production", "StillPublicFolders").Split(',', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Switched 14 Dec 2026. The server writes these itself, so they never depended on the browser rule.</summary>
    [Theory]
    [InlineData("production")]
    [InlineData("staging")]
    public void ConsentPdfsAndIndustryReportsStayPrivate(string overlay)
    {
        Read(overlay, "StillPublicFolders").Split(',').Should().NotContain(["consent", "reports"]);
    }

    /// <summary>The end state: every new file that isn't a portfolio image is private.</summary>
    [Theory]
    [InlineData("production")]
    [InlineData("staging")]
    public void NoKindOfFileIsStillPublic(string overlay)
    {
        Read(overlay, "StillPublicFolders").Should().BeEmpty();
    }

    private static string Read(string overlay, string key)
    {
        string path = Path.Combine(FindRepoRoot(), "k8s", "overlays", overlay, "api-config-patch.yaml");
        Match match = Regex.Match(File.ReadAllText(path), $@"^\s{{2}}CloudflareR2__{key}:\s*""([^""]*)""", RegexOptions.Multiline);
        match.Success.Should().BeTrue("the {0} overlay should set CloudflareR2__{1}", overlay, key);
        return match.Groups[1].Value;
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Pena_e_Arte.Application")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found.");
    }
}
