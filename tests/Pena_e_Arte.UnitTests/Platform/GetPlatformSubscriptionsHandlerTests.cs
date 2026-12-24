using FluentAssertions;
using Pena_e_Arte.Application.Platform.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Platform;

// CASH-PLANS: what the admin's Subscriptions list says about a plan paid in cash or by bank transfer.
public class GetPlatformSubscriptionsHandlerTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 20, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeDbContext _db = FakeDbContext.Create();

    [Fact]
    public async Task Each_row_says_which_plan_it_is_on_and_who_bills_it()
    {
        Plan solo = new() { Name = "Solo" };
        _db.Plans.Add(solo);
        Seed("cash", s => { s.PlanId = solo.Id; s.BilledUnitAmount = 20m; });
        Seed("trial", s => s.Status = SubscriptionStatus.Trialing);
        await _db.SaveChangesAsync();

        List<PlatformSubscriptionResponse> rows = await ListAsync();

        rows.Single(r => r.StudioName == "cash").Should().Match<PlatformSubscriptionResponse>(
            r => r.PlanId == solo.Id && r.PlanName == "Solo" && r.BilledBy == "Cash" && r.CashUnpaidSince == null);
        rows.Single(r => r.StudioName == "trial").Should().Match<PlatformSubscriptionResponse>(
            r => r.PlanId == null && r.BilledBy == null && r.CashUnpaidSince == null);
    }

    [Fact]
    public async Task An_unpaid_plan_has_both_dates_an_excluded_one_only_the_first()
    {
        DateTime end = Now.UtcDateTime.AddDays(-3);
        Seed("told", s => { Unpaid(s, end); s.CashNoticeFor = end; s.CashNoticeAt = Now.UtcDateTime.AddDays(-2); });
        Seed("not told yet", s => Unpaid(s, end));
        Seed("excluded", s => { Unpaid(s, end); s.DunningExcludedManually = true; });
        Seed("card checkout open", s => { Unpaid(s, end); s.PokSubscriptionId = "pok-1"; });
        Seed("cancelled", s => { Unpaid(s, end); s.CancelAtPeriodEnd = true; });
        await _db.SaveChangesAsync();

        Dictionary<string, PlatformSubscriptionResponse> rows = (await ListAsync()).ToDictionary(r => r.StudioName);

        (rows["told"].CashUnpaidSince, rows["told"].CashMovesToFreeOn).Should().Be((end, Now.UtcDateTime.AddDays(5)));
        (rows["not told yet"].CashUnpaidSince, rows["not told yet"].CashMovesToFreeOn).Should().Be((end, Now.UtcDateTime.AddDays(7)));
        (rows["excluded"].CashUnpaidSince, rows["excluded"].CashMovesToFreeOn).Should().Be((end, null));
        (rows["card checkout open"].CashUnpaidSince, rows["card checkout open"].CashMovesToFreeOn).Should().Be((null, null));
        (rows["cancelled"].CashUnpaidSince, rows["cancelled"].CashMovesToFreeOn).Should().Be((null, null));
    }

    private Task<List<PlatformSubscriptionResponse>> ListAsync() =>
        new GetPlatformSubscriptionsHandler(_db, new FixedTimeProvider(Now)).Handle(new GetPlatformSubscriptionsQuery(), default);

    private static void Unpaid(Subscription subscription, DateTime end)
    {
        subscription.BilledUnitAmount = 20m;
        subscription.CurrentPeriodEnd = end;
    }

    private void Seed(string name, Action<Subscription> change)
    {
        Studio studio = new() { Name = name, Slug = name.Replace(' ', '-'), IsActive = true };
        Subscription subscription = new()
        {
            StudioId = studio.Id,
            Status = SubscriptionStatus.Active,
            CurrentPeriodEnd = Now.UtcDateTime.AddDays(10),
        };
        change(subscription);
        _db.Studios.Add(studio);
        _db.Subscriptions.Add(subscription);
    }
}
