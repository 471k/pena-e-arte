using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.UnitTests.Helpers;

/// <summary>W1 S4a: a <see cref="PokCancellation"/> for handlers whose tests never reach POK (Stripe, cash, Free). Pass a
/// POK substitute to assert it was not called.</summary>
internal static class TestPokCancellation
{
    public static PokCancellation Create(IAppDbContext db, IPokSubscriptionClient? pok = null) => new(
        db,
        pok ?? Substitute.For<IPokSubscriptionClient>(),
        new PokSubscriptionSync(db, Substitute.For<ISubscriptionAccessService>(), Substitute.For<INotificationService>(),
            TimeProvider.System, NullLogger<PokSubscriptionSync>.Instance),
        Substitute.For<INotificationService>(),
        NullLogger<PokCancellation>.Instance);
}
