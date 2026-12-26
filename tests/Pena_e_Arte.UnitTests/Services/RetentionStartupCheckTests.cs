using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pena_e_Arte.Infrastructure.Services;

namespace Pena_e_Arte.UnitTests.Services;

// SUPPORT-REQUEST-RETENTION: no start on a period that would break a promise about somebody's data.
public class RetentionStartupCheckTests
{
    private static ServiceProvider Services(IConfiguration configuration) =>
        new ServiceCollection().Configure<RetentionOptions>(configuration.GetSection(RetentionOptions.Section)).BuildServiceProvider();

    private static Action Starting(string name, int days) => () => RetentionStartupCheck.Ensure(Services(
        new ConfigurationBuilder().AddInMemoryCollection([new($"{RetentionOptions.Section}:{name}", $"{days}")]).Build()));

    [Theory]
    [InlineData("ErasedClientRequestsToStudio", 0, false)]
    [InlineData("ErasedClientRequestsToStudio", 1, true)]
    [InlineData("ErasedClientRequestsToStudio", 9, true)]
    [InlineData("ErasedClientRequestsToStudio", 10, false)]
    [InlineData("ErasedClientRequestsToUs", 0, false)]
    [InlineData("ErasedClientRequestsToUs", 1, true)]
    [InlineData("ErasedClientRequestsToUs", 29, true)]
    [InlineData("ErasedClientRequestsToUs", 30, false)]
    [InlineData("SupportRequestPictures", 0, false)]
    [InlineData("SupportRequestPictures", 1, true)]
    [InlineData("SupportRequestPictures", 730, true)]
    public void StartsOnlyWithAPeriodThatKeepsThePromise(string name, int days, bool starts)
    {
        if (starts) Starting(name, days).Should().NotThrow();
        else Starting(name, days).Should().Throw<InvalidOperationException>().WithMessage($"App:RetentionDays:{name} *");
    }

    [Fact]
    public void TheValuesWeShip_AreTheDefaults_AndStart()
    {
        IConfiguration shipped = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(FindRepoRoot(), "Pena_e_Arte.API", "appsettings.json")).Build();
        ServiceProvider services = Services(shipped);

        services.GetRequiredService<IOptions<RetentionOptions>>().Value.Should().BeEquivalentTo(new RetentionOptions());
        FluentActions.Invoking(() => RetentionStartupCheck.Ensure(services)).Should().NotThrow();
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Pena e Arte.slnx"))) directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
