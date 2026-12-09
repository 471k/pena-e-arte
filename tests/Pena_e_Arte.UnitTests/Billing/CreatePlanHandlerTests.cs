using FluentAssertions;
using Pena_e_Arte.Application.Plans.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Billing;

public class CreatePlanHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();

    private CreatePlanHandler CreateSut() => new(_db);

    [Fact]
    public async Task Handle_ValidRequest_ReturnsPlanResponse()
    {
        PlanResponse result = await CreateSut().Handle(
            new CreatePlanCommand(new CreatePlanRequest(
                "Pro", 17, [new PlanPriceRequest("Monthly", 49m)])), default);

        result.Name.Should().Be("Pro");
        result.Prices.Should().ContainSingle(p => p.Interval == "Monthly" && p.Price == 49m);
        result.SubscriberCount.Should().Be(0);
    }

    [Fact]
    public async Task Handle_ValidRequest_ReturnsThePlatformCurrency()
    {
        PlanResponse result = await CreateSut().Handle(
            new CreatePlanCommand(new CreatePlanRequest(
                "Pro", 17, [new PlanPriceRequest("Monthly", 49m)])), default);

        // Not hardcoded in this test on purpose — asserted against the same constant the
        // handler reads (MrrRules.PlatformCurrency), so a future currency change can't make
        // this test pass while the handler and the constant it reads have drifted apart.
        result.Currency.Should().Be(
            Pena_e_Arte.Application.Platform.Revenue.MrrRules.PlatformCurrency.ToUpperInvariant());
    }

    [Fact]
    public async Task Handle_ValidRequest_PersistsPlan()
    {
        await CreateSut().Handle(
            new CreatePlanCommand(new CreatePlanRequest(
                "Basic", 17, [new PlanPriceRequest("Yearly", 290m)])), default);

        _db.Plans.Should().ContainSingle(p => p.Name == "Basic");
    }

    [Fact]
    public async Task Handle_ValidRequest_ReturnsNewId()
    {
        PlanResponse result = await CreateSut().Handle(
            new CreatePlanCommand(new CreatePlanRequest(
                "Enterprise", 17, [new PlanPriceRequest("Monthly", 99m)])), default);

        result.Id.Should().NotBeEmpty();
    }

    // W9: a plan price has no Stripe link any more. The request no longer carries a Stripe price id (an old admin tab
    // that still sends one is ignored by the JSON reader), and a new row never gets one.
    [Fact]
    public async Task Handle_NewPrices_NeverCarryAStripePriceId()
    {
        PlanResponse result = await CreateSut().Handle(
            new CreatePlanCommand(new CreatePlanRequest(
                "Pro", 17, [new PlanPriceRequest("Monthly", 49m), new PlanPriceRequest("Yearly", 490m)])), default);

        _db.PlanPrices.Where(p => p.PlanId == result.Id).Should().OnlyContain(p => p.StripePriceId == null);
    }

    [Fact]
    public async Task Handle_InvalidBillingInterval_ThrowsException()
    {
        Func<Task> act = () => CreateSut().Handle(
            new CreatePlanCommand(new CreatePlanRequest(
                "Pro", 17, [new PlanPriceRequest("Weekly", 49m)])), default);

        await act.Should().ThrowAsync<Exception>();
    }

    [Fact]
    public async Task Handle_WithLimitFields_PersistsAndReturnsThem()
    {
        PlanResponse result = await CreateSut().Handle(
            new CreatePlanCommand(new CreatePlanRequest(
                "Premium", 17, [new PlanPriceRequest("Monthly", 79m)],
                MaxArtists: 6,
                MaxAppointmentsPerMonth: 400,
                MaxNotificationsPerMonth: 1200,
                MaxStorageGb: 25,
                MaxLocations: 2,
                AllowApiAccess: false,
                PrioritySupport: true)), default);

        result.MaxArtists.Should().Be(6);
        result.MaxAppointmentsPerMonth.Should().Be(400);
        result.MaxNotificationsPerMonth.Should().Be(1200);
        result.MaxStorageGb.Should().Be(25);
        result.MaxLocations.Should().Be(2);
        result.PrioritySupport.Should().BeTrue();
        result.AllowApiAccess.Should().BeFalse();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(50)]
    [InlineData(null)]
    public async Task Handle_MaxSmsPerMonth_PersistsAndReturnsIt(int? sms)
    {
        PlanResponse result = await CreateSut().Handle(
            new CreatePlanCommand(new CreatePlanRequest(
                "Sms", 17, [new PlanPriceRequest("Monthly", 49m)], MaxSmsPerMonth: sms)), default);

        result.MaxSmsPerMonth.Should().Be(sms);
        _db.Plans.Single(p => p.Id == result.Id).MaxSmsPerMonth.Should().Be(sms);
    }

    // CMP1: the admin editor's campaign-email field round-trips; null = unlimited, 0 = none.
    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    [InlineData(null)]
    public async Task Handle_MaxCampaignEmailsPerMonth_PersistsAndReturnsIt(int? campaignEmails)
    {
        PlanResponse result = await CreateSut().Handle(
            new CreatePlanCommand(new CreatePlanRequest(
                "Campaigns", 17, [new PlanPriceRequest("Monthly", 49m)], MaxCampaignEmailsPerMonth: campaignEmails)), default);

        result.MaxCampaignEmailsPerMonth.Should().Be(campaignEmails);
        _db.Plans.Single(p => p.Id == result.Id).MaxCampaignEmailsPerMonth.Should().Be(campaignEmails);
    }

    [Fact]
    public async Task Handle_NoLimitFields_ReturnsNullMeaningUnlimited()
    {
        PlanResponse result = await CreateSut().Handle(
            new CreatePlanCommand(new CreatePlanRequest(
                "Pro", 17, [new PlanPriceRequest("Monthly", 99m)])), default);

        result.MaxArtists.Should().BeNull();
        result.MaxAppointmentsPerMonth.Should().BeNull();
        result.MaxStorageGb.Should().BeNull();
    }

    [Fact]
    public async Task Handle_MultiplePrices_PersistsBothIntervals()
    {
        PlanResponse result = await CreateSut().Handle(
            new CreatePlanCommand(new CreatePlanRequest(
                "Premium", 17,
                [
                    new PlanPriceRequest("Monthly", 79m),
                    new PlanPriceRequest("Yearly", 790m),
                ])), default);

        result.Prices.Should().HaveCount(2);
        _db.PlanPrices.Count(p => p.PlanId == result.Id).Should().Be(2);
    }
}
