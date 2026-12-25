using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Pena_e_Arte.UnitTests.Architecture;

/// <summary>PRIVACY-NOTICE step A (24 December 2026): the notice before the Privacy Policy changes is built and switched off.
/// A date in an overlay sends real email to every account holder, so it needs Phi's own go; that change updates this test.</summary>
public class PolicyNoticeSwitchedOffTests
{
    [Fact]
    public void NothingInTheClustersSettings_SwitchesTheNoticeOn()
    {
        string settings = Path.Combine(FindRepoRoot(), "k8s");
        string[] files = Directory.GetFiles(settings, "*.yaml", SearchOption.AllDirectories);

        files.Should().Contain(f => f.EndsWith(Path.Combine("production", "api-config-patch.yaml"), StringComparison.Ordinal));
        files.Where(f => File.ReadAllText(f).Contains("PolicyNotice__", StringComparison.OrdinalIgnoreCase)).Should().BeEmpty();
    }

    [Fact]
    public void TheAppsOwnSettings_HaveNoDate_AndNoEmails()
    {
        string api = Path.Combine(FindRepoRoot(), "Pena_e_Arte.API");
        foreach (string file in Directory.GetFiles(api, "appsettings*.json"))
        {
            IConfigurationSection notice = new ConfigurationBuilder().AddJsonFile(file).Build().GetSection("PolicyNotice");
            notice["EffectiveDate"].Should().BeNull(file);
            notice.GetValue<bool>("EmailsEnabled").Should().BeFalse(file);
        }
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Pena_e_Arte.Application")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found.");
    }
}
