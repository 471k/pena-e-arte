using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pena_e_Arte.Application.Public;
using Pena_e_Arte.Infrastructure.Services;
using Xunit;

namespace Pena_e_Arte.UnitTests.Public;

// D29 step 1: Pricing:ShowCancelExportLine decides whether /pricing shows "No contract. Cancel in the app any time.
// Export your clients, appointments and payments." It must be off unless an environment sets it.
public class PricingPageSettingsTests
{
    [Fact]
    public void ShowCancelExportLine_NoPricingSection_IsFalse()
    {
        bool shown = ReadShowCancelExportLine([]);

        shown.Should().BeFalse();
    }

    // The overlays set the environment variable Pricing__ShowCancelExportLine: "true", which the host reads as this key.
    [Theory]
    [InlineData("true", true)]
    [InlineData("True", true)]
    [InlineData("false", false)]
    public void ShowCancelExportLine_FollowsTheConfiguredValue(string configured, bool expected)
    {
        bool shown = ReadShowCancelExportLine(new() { ["Pricing:ShowCancelExportLine"] = configured });

        shown.Should().Be(expected);
    }

    [Fact]
    public void AppsettingsJson_ShipsWithTheLineOff()
    {
        string path = Path.Combine(FindRepoRoot(), "Pena_e_Arte.API", "appsettings.json");

        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));

        doc.RootElement.GetProperty("Pricing").GetProperty("ShowCancelExportLine").GetBoolean().Should().BeFalse();
    }

    // Through the real registration (AddPricingPage), as the API host wires it.
    private static bool ReadShowCancelExportLine(Dictionary<string, string?> values)
    {
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        ServiceCollection services = new();
        services.AddPricingPage(configuration);
        using ServiceProvider provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IPricingPageSettings>().ShowCancelExportLine;
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Pena_e_Arte.Application")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found.");
    }
}
