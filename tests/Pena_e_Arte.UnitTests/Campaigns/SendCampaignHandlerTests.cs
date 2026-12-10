using FluentAssertions;
using NSubstitute;
using Pena_e_Arte.Application.Campaigns.Commands;
using Pena_e_Arte.Application.Campaigns.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Campaigns;

public class SendCampaignHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly IJobScheduler _jobs = Substitute.For<IJobScheduler>();
    private readonly FixedTimeProvider _clock = new(Now);
    private readonly Guid _studioId = Guid.NewGuid();

    public SendCampaignHandlerTests() => _tenant.StudioId.Returns(_studioId);

    // The real allowance over the same fake database: the handler's refusal is the allowance's decision.
    private SendCampaignHandler CreateSut() =>
        new(_db, _tenant, _jobs, new CampaignEmailAllowance(_db, _tenant, _clock), _clock);

    private Campaign SeedDraftCampaign()
    {
        Campaign campaign = new()
        {
            StudioId = _studioId,
            Subject = "Hello",
            BodyHtml = "<p>Hi</p>",
            Audience = CampaignAudience.AllClients,
            Status = CampaignStatus.Draft,
        };
        _db.Campaigns.Add(campaign);
        _db.SaveChanges();
        return campaign;
    }

    private void SeedSubscription(bool allowMarketingCampaigns, int? maxCampaignEmails = 10_000)
    {
        Plan plan = new()
        {
            Name = "Test",
            AllowMarketingCampaigns = allowMarketingCampaigns,
            MaxCampaignEmailsPerMonth = maxCampaignEmails,
        };
        _db.Plans.Add(plan);
        _db.Subscriptions.Add(new Subscription { StudioId = _studioId, PlanId = plan.Id, Plan = plan });
        _db.SaveChanges();
    }

    /// <summary>Clients who opted in to marketing email: the audience of an AllClients campaign.</summary>
    private void SeedAudience(int count)
    {
        for (int i = 0; i < count; i++)
            _db.Clients.Add(new Client
            {
                StudioId = _studioId,
                FirstName = "C",
                LastName = "D",
                Email = $"c{i}@client.test",
                MarketingOptIn = true,
            });
        _db.SaveChanges();
    }

    /// <summary>A campaign already sent this month: <paramref name="delivered"/> emails of the allowance used.</summary>
    private void SeedSentThisMonth(int delivered)
    {
        _db.Campaigns.Add(new Campaign
        {
            StudioId = _studioId,
            Subject = "Earlier",
            BodyHtml = "b",
            Audience = CampaignAudience.AllClients,
            Status = CampaignStatus.Sent,
            RecipientCount = delivered,
            DeliveredCount = delivered,
            SentAt = Now.UtcDateTime.AddDays(-3),
            UpdatedAt = Now.UtcDateTime.AddDays(-3),
        });
        _db.SaveChanges();
    }

    [Fact]
    public async Task Handle_PlanDoesNotAllowMarketingCampaigns_ThrowsBusinessRuleViolationException()
    {
        SeedSubscription(allowMarketingCampaigns: false);
        Campaign campaign = SeedDraftCampaign();

        Func<Task> act = () => CreateSut().Handle(new SendCampaignCommand(campaign.Id), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>();
        _jobs.DidNotReceiveWithAnyArgs().EnqueueCampaignSend(default);
    }

    [Fact]
    public async Task Handle_NoSubscription_ThrowsBusinessRuleViolationException()
    {
        Campaign campaign = SeedDraftCampaign();

        Func<Task> act = () => CreateSut().Handle(new SendCampaignCommand(campaign.Id), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>();
    }

    [Fact]
    public async Task Handle_PlanAllowsMarketingCampaigns_TransitionsToSendingAndEnqueuesJob()
    {
        SeedSubscription(allowMarketingCampaigns: true);
        Campaign campaign = SeedDraftCampaign();

        CampaignResponse result = await CreateSut().Handle(new SendCampaignCommand(campaign.Id), default);

        result.Status.Should().Be(CampaignStatus.Sending.ToString());
        _jobs.Received(1).EnqueueCampaignSend(campaign.Id);
    }

    [Fact]
    public async Task Handle_AlreadySentCampaign_Is409_DuplicateItToSendAgain()
    {
        // CMP3 (RUN6): 409 with the owner's next step, not the generic 422; nothing is queued, nothing changes.
        SeedSubscription(allowMarketingCampaigns: true);
        SeedAudience(3);
        Campaign campaign = SeedDraftCampaign();
        campaign.Status = CampaignStatus.Sent;
        campaign.RecipientCount = 3;
        campaign.DeliveredCount = 3;
        await _db.SaveChangesAsync();

        Func<Task> act = () => CreateSut().Handle(new SendCampaignCommand(campaign.Id), default);

        (await act.Should().ThrowAsync<ConflictException>())
            .WithMessage("This campaign has already been sent. Duplicate it to send again.");
        _jobs.DidNotReceiveWithAnyArgs().EnqueueCampaignSend(default);
        Campaign stored = _db.Campaigns.Single(c => c.Id == campaign.Id);
        stored.Status.Should().Be(CampaignStatus.Sent);
        stored.DeliveredCount.Should().Be(3);
    }

    [Theory]
    [InlineData(CampaignStatus.Sending)]
    [InlineData(CampaignStatus.Failed)]
    public async Task Handle_SendingOrFailedCampaign_StaysTheGeneric422(CampaignStatus status)
    {
        SeedSubscription(allowMarketingCampaigns: true);
        Campaign campaign = SeedDraftCampaign();
        campaign.Status = status;
        await _db.SaveChangesAsync();

        Func<Task> act = () => CreateSut().Handle(new SendCampaignCommand(campaign.Id), default);

        (await act.Should().ThrowAsync<BusinessRuleViolationException>()).WithMessage("Only a draft campaign can be sent.");
    }

    // ── CMP1: the plan's monthly campaign-email allowance ───────────────────────

    [Fact]
    public async Task Handle_CampaignUnderTheMonthlyAllowance_IsQueued()
    {
        SeedSubscription(allowMarketingCampaigns: true, maxCampaignEmails: 10);
        SeedSentThisMonth(6);
        SeedAudience(3);
        Campaign campaign = SeedDraftCampaign();

        CampaignResponse result = await CreateSut().Handle(new SendCampaignCommand(campaign.Id), default);

        result.Status.Should().Be(CampaignStatus.Sending.ToString());
        result.RecipientCount.Should().Be(3);
        _jobs.Received(1).EnqueueCampaignSend(campaign.Id);
    }

    [Fact]
    public async Task Handle_CampaignExactlyAtTheMonthlyAllowance_IsQueued()
    {
        SeedSubscription(allowMarketingCampaigns: true, maxCampaignEmails: 10);
        SeedSentThisMonth(6);
        SeedAudience(4);
        Campaign campaign = SeedDraftCampaign();

        CampaignResponse result = await CreateSut().Handle(new SendCampaignCommand(campaign.Id), default);

        result.Status.Should().Be(CampaignStatus.Sending.ToString());
        _jobs.Received(1).EnqueueCampaignSend(campaign.Id);
    }

    [Fact]
    public async Task Handle_CampaignOverTheMonthlyAllowance_IsRefusedWhole_StaysADraft_NothingQueued()
    {
        SeedSubscription(allowMarketingCampaigns: true, maxCampaignEmails: 10);
        SeedSentThisMonth(6);
        SeedAudience(5);
        Campaign campaign = SeedDraftCampaign();

        Func<Task> act = () => CreateSut().Handle(new SendCampaignCommand(campaign.Id), default);

        (await act.Should().ThrowAsync<BusinessRuleViolationException>())
            .WithMessage("This campaign would send 5 emails; your plan has 4 left this month.");
        _jobs.DidNotReceiveWithAnyArgs().EnqueueCampaignSend(default);
        Campaign stored = _db.Campaigns.Single(c => c.Id == campaign.Id);
        stored.Status.Should().Be(CampaignStatus.Draft);
        stored.RecipientCount.Should().Be(0);
    }

    [Fact]
    public async Task Handle_PlanWithNullCap_AllowsNone_FailClosed()
    {
        // CMP3 (RUN6): null meant unlimited before; now it is 0.
        SeedSubscription(allowMarketingCampaigns: true, maxCampaignEmails: null);
        SeedAudience(5);
        Campaign campaign = SeedDraftCampaign();

        Func<Task> act = () => CreateSut().Handle(new SendCampaignCommand(campaign.Id), default);

        (await act.Should().ThrowAsync<BusinessRuleViolationException>())
            .WithMessage("This campaign would send 5 emails; your plan has 0 left this month.");
        _jobs.DidNotReceiveWithAnyArgs().EnqueueCampaignSend(default);
        _db.Campaigns.Single(c => c.Id == campaign.Id).Status.Should().Be(CampaignStatus.Draft);
    }

    [Fact]
    public async Task Handle_PlanWithoutCampaigns_IsRefusedByTheFeatureGateFirst_NotByTheAllowance()
    {
        // Free and Solo: campaigns off and an allowance of 0. The message stays the plan one.
        SeedSubscription(allowMarketingCampaigns: false, maxCampaignEmails: 0);
        SeedAudience(2);
        Campaign campaign = SeedDraftCampaign();

        Func<Task> act = () => CreateSut().Handle(new SendCampaignCommand(campaign.Id), default);

        (await act.Should().ThrowAsync<BusinessRuleViolationException>())
            .WithMessage("Marketing campaigns aren't included on this studio's plan. Upgrade to send campaigns.");
    }

    [Fact]
    public async Task Handle_ASecondCampaignWhileTheFirstIsStillSending_SeesTheFirstOnesAudienceAsUsed()
    {
        SeedSubscription(allowMarketingCampaigns: true, maxCampaignEmails: 5);
        SeedAudience(3);
        Campaign first = SeedDraftCampaign();
        Campaign second = SeedDraftCampaign();
        SendCampaignHandler sut = CreateSut();
        await sut.Handle(new SendCampaignCommand(first.Id), default);

        Func<Task> act = () => sut.Handle(new SendCampaignCommand(second.Id), default);

        (await act.Should().ThrowAsync<BusinessRuleViolationException>())
            .WithMessage("This campaign would send 3 emails; your plan has 2 left this month.");
        _jobs.Received(1).EnqueueCampaignSend(first.Id);
        _jobs.DidNotReceive().EnqueueCampaignSend(second.Id);
    }

    [Fact]
    public async Task Handle_Queued_StampsUpdatedAtFromTheClock_AndClearsAnOldFailureReason()
    {
        SeedSubscription(allowMarketingCampaigns: true, maxCampaignEmails: 10);
        Campaign campaign = SeedDraftCampaign();
        campaign.FailureReason = "old";
        await _db.SaveChangesAsync();

        CampaignResponse result = await CreateSut().Handle(new SendCampaignCommand(campaign.Id), default);

        result.FailureReason.Should().BeNull();
        _db.Campaigns.Single(c => c.Id == campaign.Id).UpdatedAt.Should().Be(Now.UtcDateTime);
    }

    // ── GET /campaigns/usage ────────────────────────────────────────────────────

    [Fact]
    public async Task GetCampaignEmailUsage_ReturnsLimitUsedAndRemaining()
    {
        SeedSubscription(allowMarketingCampaigns: true, maxCampaignEmails: 1000);
        SeedSentThisMonth(240);
        GetCampaignEmailUsageHandler sut = new(new CampaignEmailAllowance(_db, _tenant, _clock), _tenant);

        CampaignEmailUsageResponse result = await sut.Handle(new GetCampaignEmailUsageQuery(), default);

        result.Should().Be(new CampaignEmailUsageResponse(1000, 240, 760));
    }

    [Fact]
    public async Task GetCampaignEmailUsage_PlanWithNullCap_IsZero_FailClosed()
    {
        SeedSubscription(allowMarketingCampaigns: true, maxCampaignEmails: null);
        SeedSentThisMonth(240);
        GetCampaignEmailUsageHandler sut = new(new CampaignEmailAllowance(_db, _tenant, _clock), _tenant);

        CampaignEmailUsageResponse result = await sut.Handle(new GetCampaignEmailUsageQuery(), default);

        result.Should().Be(new CampaignEmailUsageResponse(0, 240, 0));
    }
}
