using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Pena_e_Arte.Application.Campaigns;
using Pena_e_Arte.Application.Campaigns.Commands;
using Pena_e_Arte.Application.Campaigns.Queries;
using Pena_e_Arte.Application.Public.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.IntegrationTests.Infrastructure;

namespace Pena_e_Arte.IntegrationTests.Application;

[Collection("Database")]
public class CampaignFlowIntegrationTests(DatabaseFixture fixture)
{
    [Fact]
    public async Task FullSendFlow_CreateDraftThenSend_JobProcessesAudienceAndUpdatesCampaign()
    {
        Guid studioId = await SeedStudio();
        await SeedActiveSubscription(studioId, allowMarketingCampaigns: true);
        Client optedIn1 = await SeedClient(studioId, marketingOptIn: true);
        Client optedIn2 = await SeedClient(studioId, marketingOptIn: true);
        await SeedClient(studioId, marketingOptIn: false);

        // 1. Owner creates a draft.
        CampaignResponse draft = await RunCreateCampaign(studioId, new CreateCampaignRequest(
            "Spring Sale", "<p>Hello</p>", nameof(CampaignAudience.AllClients)));
        draft.Status.Should().Be(CampaignStatus.Draft.ToString());

        // 2. Owner sends it.
        IJobScheduler jobs = Substitute.For<IJobScheduler>();
        CampaignResponse sent = await RunSendCampaign(studioId, draft.Id, jobs);
        sent.Status.Should().Be(CampaignStatus.Sending.ToString());
        sent.RecipientCount.Should().Be(2);

        // 3. SendCampaignJob processes the audience (invoked directly, as the enqueued job would be).
        INotificationService notifications = Substitute.For<INotificationService>();
        IMarketingOptOutSigner signer = Substitute.For<IMarketingOptOutSigner>();
        signer.Sign(Arg.Any<Guid>()).Returns("signed-token");

        await RunJob(draft.Id, notifications, signer);

        await notifications.Received(2).SendCampaignEmailAsync(
            Arg.Is<string>(to => to == optedIn1.Email || to == optedIn2.Email),
            "Spring Sale", Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());

        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        Campaign? finalCampaign = await verify.Campaigns.FirstOrDefaultAsync(c => c.Id == draft.Id);
        finalCampaign!.Status.Should().Be(CampaignStatus.Sent);
        finalCampaign.DeliveredCount.Should().Be(2);
        finalCampaign.SentAt.Should().NotBeNull();
    }

    [Fact]
    public async Task CampaignEmail_CarriesTheOneClickUnsubscribeUrlAndThePreferenceLink_ForThatClientAtThatStudio()
    {
        Guid studioId = await SeedStudio();
        await SeedActiveSubscription(studioId, allowMarketingCampaigns: true);
        Client client = await SeedClient(studioId, marketingOptIn: true);
        CampaignResponse draft = await RunCreateCampaign(studioId, new CreateCampaignRequest(
            "Flash day", "<p>Flash day on Saturday</p>", nameof(CampaignAudience.AllClients)));
        await RunSendCampaign(studioId, draft.Id, Substitute.For<IJobScheduler>());
        INotificationService notifications = Substitute.For<INotificationService>();

        await RunJob(draft.Id, notifications, SignerStub());

        string token = $"pref-{client.Id:N}-{studioId:N}";
        await notifications.Received(1).SendCampaignEmailAsync(
            client.Email,
            "Flash day",
            Arg.Is<string>(b => b.StartsWith("<p>Flash day on Saturday</p>")
                                // OPT3: the visible link is built on App:BaseUrl, not hard-coded to tattooos.co.
                                && b.Contains("href=\"https://app.example.test/unsubscribe?token=signed-token\"")
                                && !b.Contains("https://tattooos.co")
                                && b.Contains($"href=\"https://app.example.test/email-preferences#t={token}\"")),
            $"https://app.example.test/api/v1/public/unsubscribe/{token}",
            Arg.Any<CancellationToken>());
        await notifications.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task Unsubscribe_FlipsMarketingOptIn_SecondSendExcludesThatClient()
    {
        Guid studioId = await SeedStudio();
        await SeedActiveSubscription(studioId, allowMarketingCampaigns: true);
        Client client = await SeedClient(studioId, marketingOptIn: true);

        // 1. Client clicks the unsubscribe link.
        await using AppDbContext unsubDb = fixture.CreateDbContext(studioId);
        IMarketingOptOutSigner signer = Substitute.For<IMarketingOptOutSigner>();
        Guid capturedClientId = client.Id;
        signer.TryValidate("token", out Arg.Any<Guid>())
            .Returns(x => { x[1] = capturedClientId; return true; });
        WithdrawMarketingOptInHandler unsubHandler = new(unsubDb, signer);
        await unsubHandler.Handle(new WithdrawMarketingOptInCommand("token"), default);

        await using AppDbContext verify1 = fixture.CreateDbContext(studioId);
        (await verify1.Clients.FirstAsync(c => c.Id == client.Id)).MarketingOptIn.Should().BeFalse();

        // 2. A campaign sent afterward excludes this client.
        CampaignResponse draft = await RunCreateCampaign(studioId, new CreateCampaignRequest(
            "Follow-up", "<p>Hi again</p>", nameof(CampaignAudience.AllClients)));
        await RunSendCampaign(studioId, draft.Id, Substitute.For<IJobScheduler>());

        INotificationService notifications = Substitute.For<INotificationService>();
        IMarketingOptOutSigner jobSigner = Substitute.For<IMarketingOptOutSigner>();
        await RunJob(draft.Id, notifications, jobSigner);

        await notifications.DidNotReceive().SendCampaignEmailAsync(
            client.Email, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());

        await using AppDbContext verify2 = fixture.CreateDbContext(studioId);
        (await verify2.Campaigns.FirstAsync(c => c.Id == draft.Id)).DeliveredCount.Should().Be(0);
    }

    // A deleted scheduled campaign must not go out. Under job conditions (no tenant) the read bypasses the
    // global filter, so only an explicit DeletedAt predicate stops it.
    [Fact]
    public async Task SoftDeletedCampaign_UnderJobConditions_IsNotSent()
    {
        Guid studioId = await SeedStudio();
        await SeedActiveSubscription(studioId, allowMarketingCampaigns: true);
        await SeedClient(studioId, marketingOptIn: true);
        CampaignResponse draft = await RunCreateCampaign(studioId, new CreateCampaignRequest(
            "Withdrawn", "<p>Hi</p>", nameof(CampaignAudience.AllClients)));
        await RunSendCampaign(studioId, draft.Id, Substitute.For<IJobScheduler>());
        await using (AppDbContext delete = fixture.CreateDbContext(studioId))
        {
            Campaign c = await delete.Campaigns.FirstAsync(x => x.Id == draft.Id);
            c.DeletedAt = DateTime.UtcNow;
            await delete.SaveChangesAsync();
        }

        INotificationService notifications = Substitute.For<INotificationService>();
        await RunJob(draft.Id, notifications, Substitute.For<IMarketingOptOutSigner>());

        await notifications.DidNotReceive().SendCampaignEmailAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await using AppDbContext verify = fixture.CreateDbContext(Guid.Empty);
        (await verify.Campaigns.IgnoreQueryFilters().FirstAsync(c => c.Id == draft.Id)).Status
            .Should().NotBe(CampaignStatus.Sent);
    }

    // ── CMP1: the plan's monthly campaign-email allowance (real MySQL, real tenant filters) ──

    [Fact]
    public async Task OverTheMonthlyAllowance_AtQueueTime_IsRefusedWhole_NothingSent_CampaignStaysADraft()
    {
        Guid studioId = await SeedStudio();
        await SeedActiveSubscription(studioId, allowMarketingCampaigns: true, maxCampaignEmails: 3);
        await SeedSentCampaign(studioId, delivered: 2, sentAt: Now.UtcDateTime.AddDays(-2));
        await SeedClient(studioId, marketingOptIn: true);
        await SeedClient(studioId, marketingOptIn: true);
        CampaignResponse draft = await RunCreateCampaign(studioId, new CreateCampaignRequest(
            "Too big", "<p>Hello</p>", nameof(CampaignAudience.AllClients)));
        IJobScheduler jobs = Substitute.For<IJobScheduler>();

        Func<Task> act = () => RunSendCampaign(studioId, draft.Id, jobs);

        (await act.Should().ThrowAsync<BusinessRuleViolationException>())
            .WithMessage("This campaign would send 2 emails; your plan has 1 left this month.");
        jobs.DidNotReceiveWithAnyArgs().EnqueueCampaignSend(default);
        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        Campaign stored = await verify.Campaigns.FirstAsync(c => c.Id == draft.Id);
        stored.Status.Should().Be(CampaignStatus.Draft);
        stored.DeliveredCount.Should().Be(0);
    }

    [Fact]
    public async Task ExactlyAtTheMonthlyAllowance_IsQueuedAndSentInFull()
    {
        Guid studioId = await SeedStudio();
        await SeedActiveSubscription(studioId, allowMarketingCampaigns: true, maxCampaignEmails: 3);
        await SeedSentCampaign(studioId, delivered: 1, sentAt: Now.UtcDateTime.AddDays(-2));
        await SeedClient(studioId, marketingOptIn: true);
        await SeedClient(studioId, marketingOptIn: true);
        CampaignResponse draft = await RunCreateCampaign(studioId, new CreateCampaignRequest(
            "Fits", "<p>Hello</p>", nameof(CampaignAudience.AllClients)));
        await RunSendCampaign(studioId, draft.Id, Substitute.For<IJobScheduler>());
        INotificationService notifications = Substitute.For<INotificationService>();

        await RunJob(draft.Id, notifications, SignerStub());

        await notifications.Received(2).SendCampaignEmailAsync(
            Arg.Any<string>(), "Fits", Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        Campaign stored = await verify.Campaigns.FirstAsync(c => c.Id == draft.Id);
        stored.Status.Should().Be(CampaignStatus.Sent);
        stored.DeliveredCount.Should().Be(2);
        stored.FailureReason.Should().BeNull();
        (await RunUsage(studioId)).Should().Be(new CampaignEmailUsageResponse(3, 3, 0));
    }

    // Time passes between the send click and the job. Here the plan's allowance drops in between (a downgrade):
    // the job must refuse the whole campaign before the first email, and leave the reason on it.
    [Fact]
    public async Task Job_AllowanceTooSmallByTheTimeItRuns_SendsNothing_CampaignFailedWithTheOwnersMessage()
    {
        Guid studioId = await SeedStudio();
        Guid planId = await SeedActiveSubscription(studioId, allowMarketingCampaigns: true, maxCampaignEmails: 10);
        await SeedClient(studioId, marketingOptIn: true);
        await SeedClient(studioId, marketingOptIn: true);
        await SeedClient(studioId, marketingOptIn: true);
        CampaignResponse draft = await RunCreateCampaign(studioId, new CreateCampaignRequest(
            "Queued", "<p>Hello</p>", nameof(CampaignAudience.AllClients)));
        await RunSendCampaign(studioId, draft.Id, Substitute.For<IJobScheduler>());
        await using (AppDbContext change = fixture.CreateDbContext(Guid.Empty))
        {
            Plan plan = await change.Plans.FirstAsync(p => p.Id == planId);
            plan.MaxCampaignEmailsPerMonth = 2;
            await change.SaveChangesAsync();
        }
        INotificationService notifications = Substitute.For<INotificationService>();

        await RunJob(draft.Id, notifications, SignerStub());

        await notifications.DidNotReceiveWithAnyArgs().SendCampaignEmailAsync(default!, default!, default!, default!, default);
        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        Campaign stored = await verify.Campaigns.FirstAsync(c => c.Id == draft.Id);
        stored.Status.Should().Be(CampaignStatus.Failed);
        stored.DeliveredCount.Should().Be(0);
        stored.RecipientCount.Should().Be(3);
        stored.FailureReason.Should().Be("This campaign would send 3 emails; your plan has 2 left this month.");
        // The owner's list carries the reason, and a refused campaign uses none of the allowance.
        (await RunGetCampaigns(studioId)).Single(c => c.Id == draft.Id).FailureReason
            .Should().Be("This campaign would send 3 emails; your plan has 2 left this month.");
        (await RunUsage(studioId)).Should().Be(new CampaignEmailUsageResponse(2, 0, 2));
    }

    // The job runs with no tenant. Its count must be its own studio's, never zero (the filter with no tenant)
    // and never every studio's (no filter at all).
    [Fact]
    public async Task Job_UnderJobConditions_CountsOnlyItsOwnStudiosCampaigns()
    {
        Guid busyStudioId = await SeedStudio();
        await SeedActiveSubscription(busyStudioId, allowMarketingCampaigns: true, maxCampaignEmails: 3);
        await SeedSentCampaign(busyStudioId, delivered: 3, sentAt: Now.UtcDateTime.AddDays(-1));

        Guid studioId = await SeedStudio();
        await SeedActiveSubscription(studioId, allowMarketingCampaigns: true, maxCampaignEmails: 3);
        await SeedSentCampaign(studioId, delivered: 2, sentAt: Now.UtcDateTime.AddDays(-1));
        await SeedClient(studioId, marketingOptIn: true);
        CampaignResponse fits = await RunCreateCampaign(studioId, new CreateCampaignRequest(
            "Last one", "<p>Hello</p>", nameof(CampaignAudience.AllClients)));
        await RunSendCampaign(studioId, fits.Id, Substitute.For<IJobScheduler>());
        INotificationService notifications = Substitute.For<INotificationService>();

        // 2 used + 1 = exactly 3: sent. Had the other studio's 3 been counted, it would be refused.
        await RunJob(fits.Id, notifications, SignerStub());

        await notifications.Received(1).SendCampaignEmailAsync(
            Arg.Any<string>(), "Last one", Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());

        // Now the studio's own 3 are used. A second campaign queued by hand (as if it passed the check earlier)
        // is refused by the job: had the count been zero under job conditions, it would have gone out.
        Guid lateId;
        await using (AppDbContext seed = fixture.CreateDbContext(studioId))
        {
            Campaign late = new()
            {
                StudioId = studioId,
                Subject = "Late",
                BodyHtml = "<p>Hello</p>",
                Audience = CampaignAudience.AllClients,
                Status = CampaignStatus.Sending,
                RecipientCount = 1,
                UpdatedAt = Now.UtcDateTime,
            };
            seed.Campaigns.Add(late);
            await seed.SaveChangesAsync();
            lateId = late.Id;
        }
        INotificationService lateNotifications = Substitute.For<INotificationService>();

        await RunJob(lateId, lateNotifications, SignerStub());

        await lateNotifications.DidNotReceiveWithAnyArgs().SendCampaignEmailAsync(default!, default!, default!, default!, default);
        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        Campaign stored = await verify.Campaigns.FirstAsync(c => c.Id == lateId);
        stored.Status.Should().Be(CampaignStatus.Failed);
        stored.FailureReason.Should().Be("This campaign would send 1 email; your plan has 0 left this month.");
    }

    [Fact]
    public async Task Usage_CountsFromTheUtcMonthStart_AndOnlyTheCallersStudio()
    {
        Guid otherStudioId = await SeedStudio();
        await SeedActiveSubscription(otherStudioId, allowMarketingCampaigns: true, maxCampaignEmails: 1000);
        await SeedSentCampaign(otherStudioId, delivered: 500, sentAt: Now.UtcDateTime.AddDays(-1));

        Guid studioId = await SeedStudio();
        await SeedActiveSubscription(studioId, allowMarketingCampaigns: true, maxCampaignEmails: 1000);
        DateTime monthStart = new(Now.Year, Now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        await SeedSentCampaign(studioId, delivered: 300, sentAt: monthStart.AddSeconds(-1)); // last month
        await SeedSentCampaign(studioId, delivered: 40, sentAt: monthStart);                 // first instant of this one
        await SeedSentCampaign(studioId, delivered: 60, sentAt: Now.UtcDateTime.AddHours(-1));

        (await RunUsage(studioId)).Should().Be(new CampaignEmailUsageResponse(1000, 100, 900));

        // The month turns: the count starts again.
        TestClock nextMonth = new(new DateTimeOffset(monthStart.AddMonths(1), TimeSpan.Zero));
        (await RunUsage(studioId, nextMonth)).Should().Be(new CampaignEmailUsageResponse(1000, 0, 1000));
    }

    // CMP3 (RUN6): a plan with campaigns on and no cap stored (null) allows none: fail closed. It meant unlimited
    // before. The send is refused at the click (422), nothing is queued and no email goes out.
    [Fact]
    public async Task PlanWithNullCap_AllowsNone_SendRefusedAndNothingQueued()
    {
        Guid studioId = await SeedStudio();
        await SeedActiveSubscription(studioId, allowMarketingCampaigns: true, maxCampaignEmails: null);
        await SeedClient(studioId, marketingOptIn: true);
        CampaignResponse draft = await RunCreateCampaign(studioId, new CreateCampaignRequest(
            "No cap", "<p>Hello</p>", nameof(CampaignAudience.AllClients)));
        IJobScheduler jobs = Substitute.For<IJobScheduler>();

        Func<Task> send = () => RunSendCampaign(studioId, draft.Id, jobs);

        (await send.Should().ThrowAsync<BusinessRuleViolationException>())
            .WithMessage("This campaign would send 1 email; your plan has 0 left this month.");
        jobs.DidNotReceiveWithAnyArgs().EnqueueCampaignSend(default);
        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        (await verify.Campaigns.FirstAsync(c => c.Id == draft.Id)).Status.Should().Be(CampaignStatus.Draft);
        (await RunUsage(studioId)).Should().Be(new CampaignEmailUsageResponse(0, 0, 0));
    }

    // ── CMP2: one record per sent client, so a re-run never emails anyone twice ──

    // A deploy stops the job halfway: the run is cancelled right after the 2nd of 4 emails. Hangfire runs it
    // again; the second run reaches only the 2 clients who didn't get it, and the counters end at 4, not 6.
    [Fact]
    public async Task Job_StoppedHalfway_ReRun_SendsEachClientExactlyOnce_AndCountersAreRight()
    {
        Guid studioId = await SeedStudio();
        await SeedActiveSubscription(studioId, allowMarketingCampaigns: true, maxCampaignEmails: 4);
        List<Client> clients = [];
        for (int i = 0; i < 4; i++) clients.Add(await SeedClient(studioId, marketingOptIn: true));
        CampaignResponse draft = await RunCreateCampaign(studioId, new CreateCampaignRequest(
            "Halfway", "<p>Hello</p>", nameof(CampaignAudience.AllClients)));
        await RunSendCampaign(studioId, draft.Id, Substitute.For<IJobScheduler>());

        using CancellationTokenSource stop = new();
        List<string> firstRunTo = [];
        INotificationService firstRun = Substitute.For<INotificationService>();
        firstRun.When(n => n.SendCampaignEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()))
            .Do(call =>
            {
                firstRunTo.Add(call.ArgAt<string>(0));
                if (firstRunTo.Count == 2) stop.Cancel();
            });

        Func<Task> stopped = () => RunJob(draft.Id, firstRun, SignerStub(), stop.Token);

        await stopped.Should().ThrowAsync<OperationCanceledException>();
        firstRunTo.Should().HaveCount(2);
        (await RecipientRows(studioId, draft.Id)).Select(r => r.ClientId)
            .Should().BeEquivalentTo(clients.Where(c => firstRunTo.Contains(c.Email)).Select(c => c.Id));

        List<string> secondRunTo = [];
        INotificationService secondRun = Substitute.For<INotificationService>();
        secondRun.When(n => n.SendCampaignEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()))
            .Do(call => secondRunTo.Add(call.ArgAt<string>(0)));

        await RunJob(draft.Id, secondRun, SignerStub());

        secondRunTo.Should().HaveCount(2).And.NotIntersectWith(firstRunTo);
        firstRunTo.Concat(secondRunTo).Should().BeEquivalentTo(clients.Select(c => c.Email));
        List<CampaignRecipient> rows = await RecipientRows(studioId, draft.Id);
        rows.Select(r => r.ClientId).Should().OnlyHaveUniqueItems().And.BeEquivalentTo(clients.Select(c => c.Id));
        rows.Should().OnlyContain(r => r.StudioId == studioId && r.SentAt == Now.UtcDateTime);
        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        Campaign stored = await verify.Campaigns.FirstAsync(c => c.Id == draft.Id);
        stored.Status.Should().Be(CampaignStatus.Sent);
        stored.RecipientCount.Should().Be(4);
        stored.DeliveredCount.Should().Be(4);
        (await RunUsage(studioId)).Should().Be(new CampaignEmailUsageResponse(4, 4, 0));
    }

    // The email provider refuses one client. That client's row is Failed (CMP3), so the re-run of a stopped run tries
    // only them.
    [Fact]
    public async Task Job_SenderThrowsOnOneClient_AStoppedRunsReRun_SendsOnlyThatClient_AndCountersAreRight()
    {
        Guid studioId = await SeedStudio();
        await SeedActiveSubscription(studioId, allowMarketingCampaigns: true);
        Client first = await SeedClient(studioId, marketingOptIn: true);
        Client refused = await SeedClient(studioId, marketingOptIn: true);
        Client third = await SeedClient(studioId, marketingOptIn: true);
        CampaignResponse draft = await RunCreateCampaign(studioId, new CreateCampaignRequest(
            "Retry one", "<p>Hello</p>", nameof(CampaignAudience.AllClients)));
        await RunSendCampaign(studioId, draft.Id, Substitute.For<IJobScheduler>());

        INotificationService firstRun = Substitute.For<INotificationService>();
        firstRun.SendCampaignEmailAsync(refused.Email, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("provider refused")));

        await RunJob(draft.Id, firstRun, SignerStub());

        await firstRun.Received(3).SendCampaignEmailAsync(
            Arg.Any<string>(), "Retry one", Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        List<CampaignRecipient> afterFirstRows = await RecipientRows(studioId, draft.Id);
        afterFirstRows.Where(r => r.Status == CampaignRecipientStatus.Sent).Select(r => r.ClientId)
            .Should().BeEquivalentTo(new[] { first.Id, third.Id });
        afterFirstRows.Should().ContainSingle(r => r.Status == CampaignRecipientStatus.Failed)
            .Which.ClientId.Should().Be(refused.Id);
        await using (AppDbContext afterFirst = fixture.CreateDbContext(studioId))
        {
            Campaign c = await afterFirst.Campaigns.FirstAsync(x => x.Id == draft.Id);
            c.RecipientCount.Should().Be(3);
            c.DeliveredCount.Should().Be(2);
        }

        // CMP3: a finished (Sent) campaign is never run again, so the Failed client is retried only by the re-run of a
        // run that stopped before it finished: the campaign is still Sending, as a crash or deploy leaves it.
        await using (AppDbContext stop = fixture.CreateDbContext(studioId))
        {
            Campaign c = await stop.Campaigns.FirstAsync(x => x.Id == draft.Id);
            c.Status = CampaignStatus.Sending;
            c.SentAt = null;
            await stop.SaveChangesAsync();
        }

        INotificationService secondRun = Substitute.For<INotificationService>();
        await RunJob(draft.Id, secondRun, SignerStub());

        await secondRun.Received(1).SendCampaignEmailAsync(
            refused.Email, "Retry one", Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await secondRun.Received(1).SendCampaignEmailAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        List<CampaignRecipient> finalRows = await RecipientRows(studioId, draft.Id);
        finalRows.Select(r => r.ClientId)
            .Should().OnlyHaveUniqueItems().And.BeEquivalentTo(new[] { first.Id, refused.Id, third.Id });
        finalRows.Should().OnlyContain(r => r.Status == CampaignRecipientStatus.Sent);
        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        Campaign stored = await verify.Campaigns.FirstAsync(c => c.Id == draft.Id);
        stored.Status.Should().Be(CampaignStatus.Sent);
        stored.RecipientCount.Should().Be(3);
        stored.DeliveredCount.Should().Be(3);
    }

    // ── CMP3: claim before send, at most once ──

    // The row is claimed (Sending) BEFORE the provider is called: at the moment of the call it is already there.
    [Fact]
    public async Task Job_ClaimsTheRowAsSending_BeforeCallingTheProvider_ThenMarksItSent()
    {
        Guid studioId = await SeedStudio();
        await SeedActiveSubscription(studioId, allowMarketingCampaigns: true);
        Client client = await SeedClient(studioId, marketingOptIn: true);
        CampaignResponse draft = await RunCreateCampaign(studioId, new CreateCampaignRequest(
            "Claim first", "<p>Hello</p>", nameof(CampaignAudience.AllClients)));
        await RunSendCampaign(studioId, draft.Id, Substitute.For<IJobScheduler>());
        List<CampaignRecipientStatus> seenDuringSend = [];
        INotificationService notifications = Substitute.For<INotificationService>();
        notifications.When(n => n.SendCampaignEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()))
            .Do(_ => seenDuringSend.AddRange(RecipientRows(studioId, draft.Id).GetAwaiter().GetResult().Select(r => r.Status)));

        await RunJob(draft.Id, notifications, SignerStub());

        seenDuringSend.Should().Equal(CampaignRecipientStatus.Sending);
        (await RecipientRows(studioId, draft.Id)).Should().ContainSingle()
            .Which.Should().Match<CampaignRecipient>(r => r.ClientId == client.Id && r.Status == CampaignRecipientStatus.Sent);
    }

    // A send whose record failed (or a campaign mid-send during a deploy) leaves a Sending claim. A re-run never sends
    // it again: within the hour it is skipped, after the hour it becomes Unknown. Everyone else is sent once.
    [Theory]
    [InlineData(10, false)]   // a claim 10 minutes old: maybe a run still going; skipped
    [InlineData(61, true)]    // older than an hour: Unknown at the start of the run
    public async Task Job_ReRun_NeverResendsAClaimedClient_AndMarksTheOutcomeUnknown(int claimAgeMinutes, bool staleAtStart)
    {
        Guid studioId = await SeedStudio();
        await SeedActiveSubscription(studioId, allowMarketingCampaigns: true);
        Client claimed = await SeedClient(studioId, marketingOptIn: true);
        Client fresh = await SeedClient(studioId, marketingOptIn: true);
        CampaignResponse draft = await RunCreateCampaign(studioId, new CreateCampaignRequest(
            "Mid deploy", "<p>Hello</p>", nameof(CampaignAudience.AllClients)));
        await RunSendCampaign(studioId, draft.Id, Substitute.For<IJobScheduler>());
        DateTime claimedAt = Now.UtcDateTime.AddMinutes(-claimAgeMinutes);
        await using (AppDbContext db = fixture.CreateDbContext(studioId))
        {
            db.CampaignRecipients.Add(new CampaignRecipient
            {
                StudioId = studioId,
                CampaignId = draft.Id,
                ClientId = claimed.Id,
                Status = CampaignRecipientStatus.Sending,
                SentAt = claimedAt,
                CreatedAt = claimedAt,
                UpdatedAt = claimedAt,
            });
            await db.SaveChangesAsync();
        }
        INotificationService notifications = Substitute.For<INotificationService>();

        await RunJob(draft.Id, notifications, SignerStub());

        await notifications.DidNotReceive().SendCampaignEmailAsync(
            claimed.Email, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await notifications.Received(1).SendCampaignEmailAsync(
            fresh.Email, "Mid deploy", Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        List<CampaignRecipient> rows = await RecipientRows(studioId, draft.Id);
        rows.Single(r => r.ClientId == claimed.Id).Status.Should().Be(CampaignRecipientStatus.Unknown,
            staleAtStart ? "a claim older than an hour is Unknown" : "the run ends with no claim left as Sending");
        rows.Single(r => r.ClientId == fresh.Id).Status.Should().Be(CampaignRecipientStatus.Sent);
        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        Campaign stored = await verify.Campaigns.FirstAsync(c => c.Id == draft.Id);
        stored.Status.Should().Be(CampaignStatus.Sent);
        stored.RecipientCount.Should().Be(2);
        stored.DeliveredCount.Should().Be(1);
        (await RunGetCampaigns(studioId)).Single(c => c.Id == draft.Id).UnknownCount.Should().Be(1);
    }

    // The run is stopped while the provider call is in flight: the claim stays, so the next run doesn't send it again.
    [Fact]
    public async Task Job_StoppedDuringTheProviderCall_ReRun_DoesNotSendThatClientAgain()
    {
        Guid studioId = await SeedStudio();
        await SeedActiveSubscription(studioId, allowMarketingCampaigns: true);
        Client inFlight = await SeedClient(studioId, marketingOptIn: true);
        CampaignResponse draft = await RunCreateCampaign(studioId, new CreateCampaignRequest(
            "In flight", "<p>Hello</p>", nameof(CampaignAudience.AllClients)));
        await RunSendCampaign(studioId, draft.Id, Substitute.For<IJobScheduler>());
        using CancellationTokenSource stop = new();
        INotificationService firstRun = Substitute.For<INotificationService>();
        firstRun.SendCampaignEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => { stop.Cancel(); return Task.FromCanceled(stop.Token); });

        Func<Task> stopped = () => RunJob(draft.Id, firstRun, SignerStub(), stop.Token);
        await stopped.Should().ThrowAsync<OperationCanceledException>();
        (await RecipientRows(studioId, draft.Id)).Should().ContainSingle()
            .Which.Status.Should().Be(CampaignRecipientStatus.Sending);

        INotificationService secondRun = Substitute.For<INotificationService>();
        await RunJob(draft.Id, secondRun, SignerStub());

        await secondRun.DidNotReceiveWithAnyArgs().SendCampaignEmailAsync(default!, default!, default!, default!, default);
        (await RecipientRows(studioId, draft.Id)).Should().ContainSingle()
            .Which.Should().Match<CampaignRecipient>(r => r.ClientId == inFlight.Id && r.Status == CampaignRecipientStatus.Unknown);
    }

    // AddCampaignRecipientStatus: a row written before CMP3 (no Status column in the insert) reads Sent, so a re-run
    // after the deploy never sends it again.
    [Fact]
    public async Task CampaignRecipient_RowWithoutAStatus_ReadsSent()
    {
        Guid studioId = await SeedStudio();
        Client client = await SeedClient(studioId, marketingOptIn: true);
        CampaignResponse campaign = await RunCreateCampaign(studioId, new CreateCampaignRequest(
            "Before CMP3", "<p>Hello</p>", nameof(CampaignAudience.AllClients)));
        await using (AppDbContext db = fixture.CreateDbContext(studioId))
        {
            await db.Database.ExecuteSqlInterpolatedAsync($@"
                INSERT INTO campaign_recipients (Id, CampaignId, ClientId, SentAt, StudioId, CreatedAt, UpdatedAt)
                VALUES ({Guid.NewGuid()}, {campaign.Id}, {client.Id}, {Now.UtcDateTime}, {studioId}, {Now.UtcDateTime}, {Now.UtcDateTime})");
        }

        (await RecipientRows(studioId, campaign.Id)).Should().ContainSingle()
            .Which.Status.Should().Be(CampaignRecipientStatus.Sent);
    }

    // ── CMP3: a Sent campaign is never sent again ──

    [Fact]
    public async Task SendAgain_ASentCampaign_Is409_AndNothingIsQueued()
    {
        Guid studioId = await SeedStudio();
        await SeedActiveSubscription(studioId, allowMarketingCampaigns: true);
        await SeedClient(studioId, marketingOptIn: true);
        CampaignResponse draft = await RunCreateCampaign(studioId, new CreateCampaignRequest(
            "Once only", "<p>Hello</p>", nameof(CampaignAudience.AllClients)));
        await RunSendCampaign(studioId, draft.Id, Substitute.For<IJobScheduler>());
        await RunJob(draft.Id, Substitute.For<INotificationService>(), SignerStub());
        IJobScheduler jobs = Substitute.For<IJobScheduler>();

        Func<Task> again = () => RunSendCampaign(studioId, draft.Id, jobs);

        (await again.Should().ThrowAsync<ConflictException>())
            .WithMessage("This campaign has already been sent. Duplicate it to send again.");
        jobs.DidNotReceiveWithAnyArgs().EnqueueCampaignSend(default);
    }

    // A stray re-run of the job on a finished campaign (a Hangfire re-queue) sends nothing, even to new clients.
    [Fact]
    public async Task Job_OnASentCampaign_SendsNothing_EvenToClientsWhoJoinedSince()
    {
        Guid studioId = await SeedStudio();
        await SeedActiveSubscription(studioId, allowMarketingCampaigns: true);
        await SeedClient(studioId, marketingOptIn: true);
        CampaignResponse draft = await RunCreateCampaign(studioId, new CreateCampaignRequest(
            "Finished", "<p>Hello</p>", nameof(CampaignAudience.AllClients)));
        await RunSendCampaign(studioId, draft.Id, Substitute.For<IJobScheduler>());
        await RunJob(draft.Id, Substitute.For<INotificationService>(), SignerStub());
        await SeedClient(studioId, marketingOptIn: true);
        INotificationService rerun = Substitute.For<INotificationService>();

        await RunJob(draft.Id, rerun, SignerStub());

        await rerun.DidNotReceiveWithAnyArgs().SendCampaignEmailAsync(default!, default!, default!, default!, default);
        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        Campaign stored = await verify.Campaigns.FirstAsync(c => c.Id == draft.Id);
        stored.DeliveredCount.Should().Be(1);
        stored.RecipientCount.Should().Be(1);
    }

    [Fact]
    public async Task Duplicate_ASentCampaign_IsANewDraft_WithTheSameContent_ThatCanBeSent()
    {
        Guid studioId = await SeedStudio();
        await SeedActiveSubscription(studioId, allowMarketingCampaigns: true);
        await SeedClient(studioId, marketingOptIn: true);
        CampaignResponse original = await RunCreateCampaign(studioId, new CreateCampaignRequest(
            "Flash day", "<p>Hello</p>", nameof(CampaignAudience.ClientsWithNoRecentVisit), NoRecentVisitDays: 60));
        await RunSendCampaign(studioId, original.Id, Substitute.For<IJobScheduler>());
        await RunJob(original.Id, Substitute.For<INotificationService>(), SignerStub());

        CampaignResponse copy;
        await using (AppDbContext db = fixture.CreateDbContext(studioId))
            copy = await new DuplicateCampaignHandler(db, TenantFor(studioId))
                .Handle(new DuplicateCampaignCommand(original.Id), default);

        copy.Id.Should().NotBe(original.Id);
        copy.Status.Should().Be(nameof(CampaignStatus.Draft));
        copy.Subject.Should().Be("Flash day");
        copy.BodyHtml.Should().Be("<p>Hello</p>");
        copy.Audience.Should().Be(nameof(CampaignAudience.ClientsWithNoRecentVisit));
        copy.NoRecentVisitDays.Should().Be(60);
        copy.RecipientCount.Should().Be(0);
        copy.DeliveredCount.Should().Be(0);
        copy.SentAt.Should().BeNull();
        IJobScheduler jobs = Substitute.For<IJobScheduler>();
        (await RunSendCampaign(studioId, copy.Id, jobs)).Status.Should().Be(nameof(CampaignStatus.Sending));
        jobs.Received(1).EnqueueCampaignSend(copy.Id);
    }

    [Fact]
    public async Task Duplicate_AnotherStudiosCampaign_IsNotFound()
    {
        Guid studioId = await SeedStudio();
        Guid otherStudioId = await SeedStudio();
        CampaignResponse theirs = await RunCreateCampaign(otherStudioId, new CreateCampaignRequest(
            "Theirs", "<p>Hello</p>", nameof(CampaignAudience.AllClients)));

        await using AppDbContext db = fixture.CreateDbContext(studioId);
        Func<Task> act = () => new DuplicateCampaignHandler(db, TenantFor(studioId))
            .Handle(new DuplicateCampaignCommand(theirs.Id), default);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    // Two runs at once both try to record the same client: the database keeps one row.
    [Fact]
    public async Task CampaignRecipient_DuplicateCampaignAndClient_IsRefusedByTheUniqueIndex()
    {
        Guid studioId = await SeedStudio();
        Client client = await SeedClient(studioId, marketingOptIn: true);
        CampaignResponse campaign = await RunCreateCampaign(studioId, new CreateCampaignRequest(
            "Once", "<p>Hello</p>", nameof(CampaignAudience.AllClients)));
        await using (AppDbContext db = fixture.CreateDbContext(studioId))
        {
            db.CampaignRecipients.Add(new CampaignRecipient
            {
                StudioId = studioId,
                CampaignId = campaign.Id,
                ClientId = client.Id,
                SentAt = Now.UtcDateTime,
            });
            await db.SaveChangesAsync();
        }

        await using AppDbContext second = fixture.CreateDbContext(studioId);
        second.CampaignRecipients.Add(new CampaignRecipient
        {
            StudioId = studioId,
            CampaignId = campaign.Id,
            ClientId = client.Id,
            SentAt = Now.UtcDateTime.AddMinutes(1),
        });
        Func<Task> duplicate = () => second.SaveChangesAsync();

        await duplicate.Should().ThrowAsync<DbUpdateException>();
        (await RecipientRows(studioId, campaign.Id)).Should().ContainSingle();
    }

    // ── Helpers ─────────────────────────────────────────────────────────────────

    // A fixed mid-month instant, so no test here depends on the day it runs.
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly TestClock Clock = new(Now);

    private static IClientPreferenceLinkTokens PreferenceLinksStub()
    {
        IClientPreferenceLinkTokens tokens = Substitute.For<IClientPreferenceLinkTokens>();
        tokens.Issue(Arg.Any<Guid>(), Arg.Any<Guid>())
            .Returns(call => $"pref-{call.ArgAt<Guid>(0):N}-{call.ArgAt<Guid>(1):N}");
        return tokens;
    }

    private static IAppSettings AppSettingsStub()
    {
        IAppSettings settings = Substitute.For<IAppSettings>();
        settings.BaseUrl.Returns("https://app.example.test");
        return settings;
    }

    private static IMarketingOptOutSigner SignerStub()
    {
        IMarketingOptOutSigner signer = Substitute.For<IMarketingOptOutSigner>();
        signer.Sign(Arg.Any<Guid>()).Returns("signed-token");
        return signer;
    }

    /// <summary>Runs SendCampaignJob as Hangfire does: no tenant set, and the job, its allowance and its DbContext
    /// share one ICurrentTenant (one DI scope). Afterwards the tenant must be clear again.</summary>
    private async Task RunJob(
        Guid campaignId, INotificationService notifications, IMarketingOptOutSigner signer, CancellationToken ct = default)
    {
        CurrentTenantService jobTenant = new();
        await using AppDbContext jobDb = fixture.CreateDbContext(jobTenant);
        SendCampaignJob job = new(
            jobDb, notifications, signer, PreferenceLinksStub(), AppSettingsStub(), new CampaignEmailAllowance(jobDb, jobTenant, Clock),
            jobTenant, Clock,
            NullLogger<SendCampaignJob>.Instance);

        try
        {
            await job.RunAsync(campaignId, ct);
        }
        finally
        {
            jobTenant.IsSet.Should().BeFalse("the job clears the tenant it set for its run, also when the run is stopped");
        }
    }

    private async Task<List<CampaignRecipient>> RecipientRows(Guid studioId, Guid campaignId)
    {
        await using AppDbContext db = fixture.CreateDbContext(studioId);
        return await db.CampaignRecipients.Where(r => r.CampaignId == campaignId).ToListAsync();
    }

    private async Task<CampaignEmailUsageResponse> RunUsage(Guid studioId, TimeProvider? clock = null)
    {
        CurrentTenantService tenant = new();
        tenant.SetTenant(studioId);
        await using AppDbContext db = fixture.CreateDbContext(tenant);
        GetCampaignEmailUsageHandler handler = new(new CampaignEmailAllowance(db, tenant, clock ?? Clock), tenant);
        return await handler.Handle(new GetCampaignEmailUsageQuery(), default);
    }

    private async Task<IReadOnlyList<CampaignResponse>> RunGetCampaigns(Guid studioId)
    {
        await using AppDbContext db = fixture.CreateDbContext(studioId);
        return await new GetCampaignsHandler(db).Handle(new GetCampaignsQuery(), default);
    }

    private async Task SeedSentCampaign(Guid studioId, int delivered, DateTime sentAt)
    {
        await using AppDbContext db = fixture.CreateDbContext(studioId);
        db.Campaigns.Add(new Campaign
        {
            StudioId = studioId,
            Subject = "Earlier",
            BodyHtml = "<p>Earlier</p>",
            Audience = CampaignAudience.AllClients,
            Status = CampaignStatus.Sent,
            RecipientCount = delivered,
            DeliveredCount = delivered,
            SentAt = sentAt,
            UpdatedAt = sentAt,
        });
        await db.SaveChangesAsync();
    }

    private async Task<Guid> SeedStudio()
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        Studio studio = new()
        {
            Name = "Campaign Test Studio",
            Slug = ("camp-" + Guid.NewGuid().ToString("N"))[..20],
            City = "Porto",
            OwnerEmail = $"camp{Guid.NewGuid():N}@test.com",
            IsActive = true,
            TrialExpiresAt = DateTime.UtcNow.AddDays(14),
        };
        db.Studios.Add(studio);
        await db.SaveChangesAsync();
        return studio.Id;
    }

    private async Task<Guid> SeedActiveSubscription(
        Guid studioId, bool allowMarketingCampaigns, int? maxCampaignEmails = 10_000)
    {
        await using AppDbContext db = fixture.CreateDbContext(studioId);
        Plan plan = new()
        {
            Name = "Pro Campaign Test",
            AllowMarketingCampaigns = allowMarketingCampaigns,
            MaxCampaignEmailsPerMonth = maxCampaignEmails,
        };
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 49m });
        db.Plans.Add(plan);
        db.Subscriptions.Add(new Subscription { StudioId = studioId, PlanId = plan.Id });
        await db.SaveChangesAsync();
        return plan.Id;
    }

    private async Task<Client> SeedClient(Guid studioId, bool marketingOptIn)
    {
        await using AppDbContext db = fixture.CreateDbContext(studioId);
        Client client = new()
        {
            StudioId = studioId,
            FirstName = "C",
            LastName = "D",
            Email = $"{Guid.NewGuid():N}@client.test",
            MarketingOptIn = marketingOptIn,
        };
        db.Clients.Add(client);
        await db.SaveChangesAsync();
        return client;
    }

    private async Task<CampaignResponse> RunCreateCampaign(Guid studioId, CreateCampaignRequest req)
    {
        await using AppDbContext db = fixture.CreateDbContext(studioId);
        CreateCampaignHandler handler = new(db, TenantFor(studioId));
        return await handler.Handle(new CreateCampaignCommand(req), default);
    }

    private async Task<CampaignResponse> RunSendCampaign(Guid studioId, Guid campaignId, IJobScheduler jobs)
    {
        CurrentTenantService tenant = new();
        tenant.SetTenant(studioId);
        await using AppDbContext db = fixture.CreateDbContext(tenant);
        SendCampaignHandler handler = new(db, tenant, jobs, new CampaignEmailAllowance(db, tenant, Clock), Clock);
        return await handler.Handle(new SendCampaignCommand(campaignId), default);
    }

    private static ICurrentTenant TenantFor(Guid studioId)
    {
        CurrentTenantService t = new();
        t.SetTenant(studioId);
        return t;
    }
}
