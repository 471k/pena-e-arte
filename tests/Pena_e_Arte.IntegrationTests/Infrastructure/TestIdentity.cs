using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Services;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>The device a test pretends to be: which session its access token names, and what it looks like.</summary>
public sealed class FakeRequestSession : IRequestSessionContext
{
    public Guid? SessionId { get; set; }
    public string DeviceLabel { get; set; } = "Test device";
    public string? IpPrefix { get; set; }
}

/// <summary>
/// The one place tests build the real <see cref="IdentityService"/>. Its sessions live in the fixture's database,
/// through a context of its own (sessions share no tracked rows with the UserManager's store).
/// </summary>
public static class TestIdentity
{
    public static IdentityService Create(
        UserManager<IdentityUser> users,
        IConfiguration config,
        DatabaseFixture fixture,
        IRequestSessionContext? device = null,
        TimeProvider? time = null,
        ILogger<IdentityService>? logger = null,
        IJobScheduler? jobs = null,
        Pena_e_Arte.Infrastructure.Persistence.AppDbContext? db = null,
        ISessionRevocationStore? revocations = null,
        ISignInPace? signInPace = null,
        ITwoStepService? twoStep = null,
        ITwoStepTickets? tickets = null) =>
        new(users, config, db ?? fixture.CreateDbContext(Guid.Empty), device ?? new FakeRequestSession(),
            time ?? TimeProvider.System, logger ?? NullLogger<IdentityService>.Instance,
            jobs ?? NSubstitute.Substitute.For<IJobScheduler>(),
            revocations ?? NSubstitute.Substitute.For<ISessionRevocationStore>(),
            signInPace ?? NSubstitute.Substitute.For<ISignInPace>(), new StandInPassword(),
            twoStep ?? NSubstitute.Substitute.For<ITwoStepService>(),
            tickets ?? NSubstitute.Substitute.For<ITwoStepTickets>());

    /// <summary>For a hand-built host with the real <see cref="IdentityService"/>: nobody has to wait (that needs Redis), and nobody
    /// has two-step sign-in.</summary>
    public static IServiceCollection AddFreePace(this IServiceCollection services)
    {
        services.TryAddSingleton(NSubstitute.Substitute.For<ISignInPace>());
        services.TryAddSingleton(NSubstitute.Substitute.For<IAuthMailPace>());
        services.TryAddSingleton<StandInPassword>();
        services.TryAddSingleton(NSubstitute.Substitute.For<ITwoStepService>());
        services.TryAddSingleton(NSubstitute.Substitute.For<ITwoStepTickets>());
        return services;
    }
}
