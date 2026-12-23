using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace Pena_e_Arte.UnitTests.Architecture;

/// <summary>MESSAGES-REST step 5: photos in messages are on in staging and off in production until the Privacy Policy names
/// them. One line in each overlay decides; this reads both, so neither can be changed by accident.</summary>
public class MessagePhotosProductionSettingTests
{
    [Theory]
    [InlineData("production", "false")]
    [InlineData("staging", "true")]
    public void EachEnvironment_SaysWhetherPhotosAreOn(string environment, string expected)
    {
        string path = Path.Combine(FindRepoRoot(), "k8s", "overlays", environment, "api-config-patch.yaml");
        MatchCollection matches = Regex.Matches(File.ReadAllText(path), @"^\s{2}Messaging__PhotosEnabled:\s*""([^""]*)""", RegexOptions.Multiline);

        matches.Should().ContainSingle().Which.Groups[1].Value.Should().Be(expected);
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Pena_e_Arte.Application")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found.");
    }
}
