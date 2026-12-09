using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.UnitTests.Helpers;

/// <summary>W1 S4c: a <see cref="PokUpgradeCompletion"/> for handlers whose tests may meet an upgrade checkout (finalize,
/// the event job). Pass the same POK substitute and clock as the handler under test.</summary>
internal static class TestPokUpgradeCompletion
{
    public static PokUpgradeCompletion Create(
        IAppDbContext db, IPokSubscriptionClient pok, TimeProvider? clock = null, IJobScheduler? jobs = null,
        INotificationService? notifications = null)
    {
        INotificationService mail = notifications ?? Substitute.For<INotificationService>();
        PokSubscriptionSync sync = new(db, Substitute.For<ISubscriptionAccessService>(), mail, clock ?? TimeProvider.System,
            NullLogger<PokSubscriptionSync>.Instance);
        return new PokUpgradeCompletion(
            db, pok, new PokCancellation(db, pok, sync, mail, TestPokCancellation.PokMode(), NullLogger<PokCancellation>.Instance),
            Substitute.For<ISubscriptionAccessService>(), jobs ?? Substitute.For<IJobScheduler>(), clock ?? TimeProvider.System,
            NullLogger<PokUpgradeCompletion>.Instance);
    }
}
