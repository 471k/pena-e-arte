using FluentAssertions;
using MediatR;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Jobs;

/// <summary>
/// W9 (9 Dec 2026): the four jobs that talk to POK Subscriptions. With <c>Billing:Provider = None</c> (staging, local)
/// each run sends nothing and logs one Information line; with <c>Pok</c> each sends its command as before.
/// </summary>
public class PokJobsBillingModeTests
{
    private readonly ISender _sender = Substitute.For<ISender>();

    private static IBillingProviderSettings Mode(BillingProvider provider)
    {
        IBillingProviderSettings settings = Substitute.For<IBillingProviderSettings>();
        settings.Provider.Returns(provider);
        return settings;
    }

    private static void ShouldHaveLoggedOneSkip<T>(ListLogger<T> logger, string job)
    {
        logger.Entries.Should().ContainSingle();
        logger.Entries[0].Level.Should().Be(LogLevel.Information);
        logger.Entries[0].Message.Should().Be(
            $"{job}: skipped, Billing:Provider is None (no POK Subscriptions in this environment)");
    }

    [Fact]
    public async Task In_None_mode_the_reconciliation_job_sends_nothing_and_logs_one_Information_line()
    {
        ListLogger<PokSubscriptionReconciliationJob> logger = new();

        await new PokSubscriptionReconciliationJob(_sender, Mode(BillingProvider.None), logger).RunAsync();

        _sender.ReceivedCalls().Should().BeEmpty();
        ShouldHaveLoggedOneSkip(logger, nameof(PokSubscriptionReconciliationJob));
    }

    [Fact]
    public async Task In_None_mode_the_event_job_sends_nothing_and_logs_one_Information_line()
    {
        ListLogger<ProcessPokSubscriptionEventJob> logger = new();

        await new ProcessPokSubscriptionEventJob(_sender, Mode(BillingProvider.None), logger).ExecuteAsync(Guid.NewGuid());

        _sender.ReceivedCalls().Should().BeEmpty();
        ShouldHaveLoggedOneSkip(logger, nameof(ProcessPokSubscriptionEventJob));
    }

    [Fact]
    public async Task In_None_mode_the_cancel_after_suspension_job_sends_nothing_and_logs_one_Information_line()
    {
        ListLogger<PokCancelOnSuspensionJob> logger = new();

        await new PokCancelOnSuspensionJob(_sender, Mode(BillingProvider.None), logger).ExecuteAsync(Guid.NewGuid(), null);

        _sender.ReceivedCalls().Should().BeEmpty();
        ShouldHaveLoggedOneSkip(logger, nameof(PokCancelOnSuspensionJob));
    }

    [Fact]
    public async Task In_None_mode_the_cancel_replaced_subscription_job_sends_nothing_and_logs_one_Information_line()
    {
        ListLogger<PokCancelReplacedSubscriptionJob> logger = new();

        await new PokCancelReplacedSubscriptionJob(_sender, Mode(BillingProvider.None), logger).ExecuteAsync(Guid.NewGuid(), null);

        _sender.ReceivedCalls().Should().BeEmpty();
        ShouldHaveLoggedOneSkip(logger, nameof(PokCancelReplacedSubscriptionJob));
    }

    [Fact]
    public async Task In_Pok_mode_the_reconciliation_job_reconciles_and_sends_the_plan_change_reminders()
    {
        ListLogger<PokSubscriptionReconciliationJob> logger = new();

        await new PokSubscriptionReconciliationJob(_sender, Mode(BillingProvider.Pok), logger).RunAsync();

        await _sender.Received(1).Send(Arg.Any<ReconcilePokSubscriptionsCommand>(), Arg.Any<CancellationToken>());
        await _sender.Received(1).Send(Arg.Any<SendPokPlanChangeRemindersCommand>(), Arg.Any<CancellationToken>());
        logger.Messages(LogLevel.Information).Should().NotContain(m => m.Contains("skipped"));
    }

    [Fact]
    public async Task In_Pok_mode_the_event_and_the_two_cancel_jobs_send_their_commands()
    {
        Guid eventId = Guid.NewGuid();
        Guid studioId = Guid.NewGuid();
        Guid upgradeId = Guid.NewGuid();
        IBillingProviderSettings pok = Mode(BillingProvider.Pok);

        await new ProcessPokSubscriptionEventJob(_sender, pok, new ListLogger<ProcessPokSubscriptionEventJob>())
            .ExecuteAsync(eventId);
        await new PokCancelOnSuspensionJob(_sender, pok, new ListLogger<PokCancelOnSuspensionJob>())
            .ExecuteAsync(studioId, null);
        await new PokCancelReplacedSubscriptionJob(_sender, pok, new ListLogger<PokCancelReplacedSubscriptionJob>())
            .ExecuteAsync(upgradeId, null);

        await _sender.Received(1).Send(new ProcessPokSubscriptionEventCommand(eventId), Arg.Any<CancellationToken>());
        await _sender.Received(1).Send(new CancelPokAfterSuspensionCommand(studioId), Arg.Any<CancellationToken>());
        await _sender.Received(1).Send(new CancelReplacedPokSubscriptionCommand(upgradeId), Arg.Any<CancellationToken>());
    }
}
