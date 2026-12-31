using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using Pena_e_Arte.Application.Auth.TwoStep;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>
/// For a hand-built test host that maps many endpoints: whatever the application's handlers and the endpoints themselves
/// ask for and the test hasn't registered (email, storage, payments, Redis) becomes a stand-in that answers nothing.
/// Call it last. Handlers a test is about need their real services registered before it.
/// </summary>
public static class HandlerStandIns
{
    public static IServiceCollection AddStandInsForTheRest(this IServiceCollection services, params Assembly[] alsoFrom)
    {
        services.TryAddScoped<ClientRecordLinker>();
        services.TryAddScoped<TwoStepGuard>();
        services.TryAddScoped<TwoStepNews>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddFreePace();

        Assembly application = typeof(IAppDbContext).Assembly;
        Assembly[] ours = [application, typeof(ICurrentUser).Assembly, .. alsoFrom];
        IEnumerable<Type> asked = application.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false })
            .SelectMany(t => t.GetConstructors())
            .Concat<MethodBase>(alsoFrom.SelectMany(a => a.GetTypes())
                .SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly)))
            .SelectMany(m => m.GetParameters())
            .Select(p => p.ParameterType)
            .Where(t => t is { IsInterface: true, IsGenericType: false } && ours.Contains(t.Assembly))
            .Distinct();

        foreach (Type service in asked)
            services.TryAddSingleton(service, _ => Substitute.For([service], []));
        return services;
    }
}
