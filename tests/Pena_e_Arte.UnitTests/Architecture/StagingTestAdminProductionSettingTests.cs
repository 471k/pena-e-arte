using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace Pena_e_Arte.UnitTests.Architecture;

/// <summary>
/// STAGING-TEST-ADMIN (D4): the staging test admin can never reach production. Its switch and email live only in the
/// staging overlay, its password only in cd.yml's staging secret step; the base manifests and the production overlay
/// never mention it. (The third guard, the seeder's startup throw, is StagingTestAdminSeederGuardTests.) Names only:
/// the password's value is a GitHub secret.
/// </summary>
public class StagingTestAdminProductionSettingTests
{
    private static readonly Regex Mention = new("StagingTestAdmin|STAGING_TEST_ADMIN", RegexOptions.IgnoreCase);

    [Fact]
    public void Production_overlay_and_base_manifests_never_mention_the_staging_test_admin()
    {
        string root = FindRepoRoot();
        foreach (string dir in new[] { Path.Combine("k8s", "overlays", "production"), Path.Combine("k8s", "base") })
        {
            string full = Path.Combine(root, dir);
            Directory.Exists(full).Should().BeTrue($"{dir} is where the production manifests live");
            foreach (string file in Directory.EnumerateFiles(full, "*", SearchOption.AllDirectories))
                Mention.IsMatch(File.ReadAllText(file)).Should().BeFalse(
                    $"{Path.GetRelativePath(root, file)} is deployed to production, and the staging test admin must never exist there");
        }
    }

    [Fact]
    public void Staging_overlay_switches_it_on_with_its_own_address()
    {
        string overlay = File.ReadAllText(Path.Combine(FindRepoRoot(), "k8s", "overlays", "staging", "api-config-patch.yaml"));

        overlay.Should().MatchRegex(@"(?m)^\s*StagingTestAdmin__Enabled:\s*""true""\s*$");
        overlay.Should().MatchRegex(@"(?m)^\s*StagingTestAdmin__Email:\s*""[^""]+@[^""]+""\s*$");
        Regex.IsMatch(overlay, @"(?m)^\s*StagingTestAdmin__Password\s*:").Should().BeFalse("the password is a secret, never in the overlay");
    }

    [Fact]
    public void Cd_passes_the_password_only_in_the_staging_secret_step()
    {
        string cd = File.ReadAllText(Path.Combine(FindRepoRoot(), ".github", "workflows", "cd.yml"));

        MatchCollection mentions = Mention.Matches(cd);
        mentions.Count.Should().Be(2, "one line in cd.yml: the key name and the secret name, nowhere else");

        int stagingStep = cd.IndexOf("- name: Populate tattooos-api-secrets (staging)", StringComparison.Ordinal);
        stagingStep.Should().BeGreaterThan(0);
        int nextStep = cd.IndexOf("- name:", stagingStep + 1, StringComparison.Ordinal);
        if (nextStep < 0) nextStep = cd.Length;

        foreach (Match m in mentions)
            m.Index.Should().BeInRange(stagingStep, nextStep, "only staging's tattooos-api-secrets may carry it");

        cd.Should().Contain(@"--from-literal=StagingTestAdmin__Password=""${{ secrets.STAGING_TEST_ADMIN_PASSWORD }}""");
    }

    [Fact]
    public void Program_runs_the_seeder_after_the_admin_bootstrapper()
    {
        string program = File.ReadAllText(Path.Combine(FindRepoRoot(), "Pena_e_Arte.API", "Program.cs"));

        int bootstrapper = program.IndexOf("await AdminBootstrapper.RunAsync(", StringComparison.Ordinal);
        int seeder = program.IndexOf("await StagingTestAdminSeeder.RunAsync(", StringComparison.Ordinal);

        bootstrapper.Should().BeGreaterThan(0);
        seeder.Should().BeGreaterThan(bootstrapper,
            "the bootstrapper skips once any admin exists: on a fresh database the real first admin must come first (D7)");
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Pena_e_Arte.Application")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found.");
    }
}
