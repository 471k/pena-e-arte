using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Application.Platform.Commands;
using Pena_e_Arte.Application.Platform.Queries;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Xunit;

namespace Pena_e_Arte.UnitTests.Billing.PokSubscriptions;

// W1 S3: until S4, the admin cancels a POK-billed studio on POK. A local cancel would leave POK charging, and POK's
// next renewal would activate the studio again. The review (quote) and the cancel refuse alike; other studios don't.
public class PokAdminCancelGuardTests
{
    private readonly PokLifecycleTestBed _bed = new();
    private readonly IStripeBillingService _stripe = Substitute.For<IStripeBillingService>();

    private CancelSubscriptionHandler Cancel() => new(
        _bed.Db, _stripe, Substitute.For<ICurrentUser>(), _bed.Clock, NullLogger<CancelSubscriptionHandler>.Instance);

    private GetAdminCancellationQuoteHandler Quote() => new(_bed.Db, _bed.Clock);

    [Theory]
    [InlineData(SubscriptionStatus.Active)]
    [InlineData(SubscriptionStatus.PastDue)]
    public async Task The_admin_review_and_cancel_refuse_a_POK_billed_studio_and_change_nothing(SubscriptionStatus status)
    {
        _bed.SeedBilled(s => s.Status = status);

        Func<Task> review = () => Quote().Handle(new GetAdminCancellationQuoteQuery(_bed.Studio.Id), default);
        Func<Task> cancel = () => Cancel().Handle(new CancelSubscriptionCommand(_bed.Studio.Id), default);

        (await review.Should().ThrowAsync<ConflictException>()).WithMessage(PokBilledSubscription.AdminCancelOnPokFirst);
        (await cancel.Should().ThrowAsync<ConflictException>()).WithMessage(PokBilledSubscription.AdminCancelOnPokFirst);
        _bed.Db.ChangeTracker.Clear();
        (await _bed.Db.Subscriptions.SingleAsync()).Status.Should().Be(status);
    }

    [Fact]
    public async Task A_cash_studio_with_an_open_POK_checkout_still_gets_its_review()
    {
        _bed.SeedBilled(s => s.BilledUnitAmount = 25m); // not billed on the POK row (22): cash

        Func<Task> review = () => Quote().Handle(new GetAdminCancellationQuoteQuery(_bed.Studio.Id), default);

        await review.Should().NotThrowAsync();
    }
}
