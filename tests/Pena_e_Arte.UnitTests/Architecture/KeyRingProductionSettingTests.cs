using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace Pena_e_Arte.UnitTests.Architecture;

/// <summary>
/// RUN18 (PN-KEYRING, D3): production and staging encrypt the Data Protection key ring with a key from
/// tattooos-api-secrets and refuse to start without it. The staged rollout's temporary opt-out
/// (DataProtection__AllowUnencryptedKeyRing in the production overlay) is gone; these tests keep it gone and keep the
/// key wired to both environments in cd.yml. Names only: the key's value is a GitHub secret.
/// </summary>
public class KeyRingProductionSettingTests
{
    [Theory]
    [InlineData("production")]
    [InlineData("staging")]
    public void No_overlay_allows_an_unencrypted_key_ring(string overlay)
    {
        string path = Path.Combine(FindRepoRoot(), "k8s", "overlays", overlay, "api-config-patch.yaml");
        if (!File.Exists(path))
            return;

        Regex.IsMatch(File.ReadAllText(path), @"^\s*DataProtection__AllowUnencryptedKeyRing\s*:", RegexOptions.Multiline)
            .Should().BeFalse($"the {overlay} API must refuse to start without its key-ring key (fail closed)");
    }

    [Fact]
    public void Cd_gives_production_and_staging_their_own_key_ring_key()
    {
        string cd = File.ReadAllText(Path.Combine(FindRepoRoot(), ".github", "workflows", "cd.yml"));

        cd.Should().Contain(@"--from-literal=DataProtection__KeyEncryptionKey=""${{ secrets.DATA_PROTECTION_KEY_ENCRYPTION_KEY }}""")
            .And.Contain(@"--from-literal=DataProtection__KeyEncryptionKey=""${{ secrets.STAGING_DATA_PROTECTION_KEY_ENCRYPTION_KEY }}""");
        Regex.Matches(cd, @"DataProtection__KeyEncryptionKey=").Count.Should().Be(2, "one key per environment");
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Pena_e_Arte.Application")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found.");
    }
}
