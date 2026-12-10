using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

[Collection("Database")]
public class ManualReminderJobTests(DatabaseFixture fixture)
{
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly IRealtimeNotifier _realtime = Substitute.For<IRealtimeNotifier>();
    private readonly IAppSettings _appSettings = AppSettingsAt("https://app.example.test");
    private readonly IClientPreferenceLinkTokens _preferenceLinks = PreferenceLinks();

    // OPT2: a stand-in token that names the client and studio it was issued for.
    private static IClientPreferenceLinkTokens PreferenceLinks()
    {
        IClientPreferenceLinkTokens tokens = Substitute.For<IClientPreferenceLinkTokens>();
        tokens.Issue(Arg.Any<Guid>(), Arg.Any<Guid>())
            .Returns(call => $"pref-{call.ArgAt<Guid>(0):N}-{call.ArgAt<Guid>(1):N}");
        return tokens;
    }

    private static IAppSettings AppSettingsAt(string baseUrl)
    {
        IAppSettings settings = Substitute.For<IAppSettings>();
        settings.BaseUrl.Returns(baseUrl);
        return settings;
    }

    private ManualReminderJob CreateSut(AppDbContext db) =>
        new(_notifications, db, _realtime, new UnlimitedSmsAllowance(), _appSettings, _preferenceLinks, NullLogger<ManualReminderJob>.Instance);

    private ManualReminderJob CreateSutWithRealAllowance(AppDbContext db) =>
        new(_notifications, db, _realtime, RealAllowance(db), _appSettings, _preferenceLinks, NullLogger<ManualReminderJob>.Instance);

    // W3: the studio's plan (SMS allowance) and the SMS it has already sent this month.
    private async Task SeedSmsPlan(Guid studioId, int? maxSms, int smsSentThisMonth, bool addStudio)
    {
        await using AppDbContext setup = fixture.CreateDbContext(Guid.Empty);
        Plan plan = new() { Name = $"W3 {maxSms}", MaxSmsPerMonth = maxSms };
        setup.Plans.Add(plan);
        if (addStudio)
            setup.Studios.Add(new Studio
            {
                Id = studioId,
                Name = "Test Studio",
                Slug = $"w3-{studioId:N}",
                OwnerEmail = "owner@test.com",
            });
        setup.Subscriptions.Add(new Subscription
        {
            StudioId = studioId,
            PlanId = plan.Id,
            Status = SubscriptionStatus.Active,
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(30),
            GracePeriodEnd = DateTime.UtcNow.AddDays(37),
        });
        for (int i = 0; i < smsSentThisMonth; i++)
            setup.NotificationLogs.Add(new NotificationLog
            {
                StudioId = studioId,
                RecipientType = NotificationRecipientType.Client,
                Channel = NotificationChannel.Sms,
                Body = "earlier",
                SentAt = DateTime.UtcNow,
                IsSuccess = true,
            });
        await setup.SaveChangesAsync();
    }

    private SmsAllowance RealAllowance(AppDbContext db) => new(
        db, _notifications, new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())),
        TimeProvider.System, NullLogger<SmsAllowance>.Instance);

    [Fact]
    public async Task SendAsync_UnderTheSmsAllowance_SendsTheSms()
    {
        Guid studioId = Guid.NewGuid();
        (Guid reminderId, _) = await SeedReminder(studioId);
        await SeedSmsPlan(studioId, maxSms: 50, smsSentThisMonth: 49, addStudio: true);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSutWithRealAllowance(db).SendAsync(reminderId);

        await _notifications.Received(1).SendSmsAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        (await verify.ManualReminders.SingleAsync(m => m.Id == reminderId)).Status.Should().Be(ManualReminderStatus.Sent);
    }

    [Fact]
    public async Task SendAsync_SmsAllowanceUsed_ClientWithEmail_GoesByEmailInstead()
    {
        Guid studioId = Guid.NewGuid();
        (Guid reminderId, _) = await SeedReminder(studioId, clientId: Guid.NewGuid());
        await SeedSmsPlan(studioId, maxSms: 0, smsSentThisMonth: 0, addStudio: true);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSutWithRealAllowance(db).SendAsync(reminderId);

        await _notifications.DidNotReceiveWithAnyArgs().SendSmsAsync(default!, default!, default);
        await _notifications.Received(1).SendEmailAsync(
            Arg.Any<string>(), "Reminder from Test Studio (SMS allowance used)",
            Arg.Is<string>(b => !b.Contains("Reply STOP")), Arg.Any<CancellationToken>());

        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        ManualReminder reminder = await verify.ManualReminders.SingleAsync(m => m.Id == reminderId);
        reminder.Status.Should().Be(ManualReminderStatus.Sent);
        reminder.FailureReason.Should().BeNull();
        NotificationLog log = await verify.NotificationLogs.SingleAsync();
        log.Channel.Should().Be(NotificationChannel.Email);
        await _realtime.Received(1).NotifyStudioAsync(
            studioId, "NotificationReceived", Arg.Any<object>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendAsync_SmsAllowanceUsed_NoEmailToUse_SendsNothing_MarksFailedPlanLimit()
    {
        Guid studioId = Guid.NewGuid();
        (Guid reminderId, _) = await SeedReminder(studioId); // walk-in: phone only
        await SeedSmsPlan(studioId, maxSms: 50, smsSentThisMonth: 50, addStudio: true);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSutWithRealAllowance(db).SendAsync(reminderId);

        await _notifications.DidNotReceiveWithAnyArgs().SendSmsAsync(default!, default!, default);
        await _notifications.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);

        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        ManualReminder reminder = await verify.ManualReminders.SingleAsync(m => m.Id == reminderId);
        reminder.Status.Should().Be(ManualReminderStatus.Failed);
        reminder.FailureReason.Should().Be(ManualReminderFailureReason.PlanLimit);
        reminder.SentAt.Should().NotBeNull();
        (await verify.NotificationLogs.CountAsync()).Should().Be(50, "nothing new was logged");
    }

    // ── OPT1: the client's manual reminder email preference ────────────────────────────────────────────────

    private async Task SeedPreference(Guid userId, Guid studioId, NotificationType type, bool enabled)
    {
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        ctx.ClientNotificationPreferences.Add(new ClientNotificationPreference
        {
            UserId = userId,
            StudioId = studioId,
            Type = type,
            Channel = NotificationChannel.Email,
            IsEnabled = enabled,
        });
        await ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task SendAsync_ManualEmailOff_UnderTheSmsAllowance_SmsGoesExactlyAsToday_Sent()
    {
        Guid studioId = Guid.NewGuid();
        Guid userId = Guid.NewGuid();
        (Guid reminderId, _) = await SeedReminder(studioId, clientId: Guid.NewGuid(), clientUserId: userId);
        await SeedPreference(userId, studioId, NotificationType.ManualReminder, enabled: false);
        await SeedSmsPlan(studioId, maxSms: 50, smsSentThisMonth: 49, addStudio: true);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSutWithRealAllowance(db).SendAsync(reminderId);

        await _notifications.Received(1).SendSmsAsync(
            "+351900000000", Arg.Is<string>(b => b.Contains("Reply STOP")), Arg.Any<CancellationToken>());
        await _notifications.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        ManualReminder reminder = await verify.ManualReminders.SingleAsync(m => m.Id == reminderId);
        reminder.Status.Should().Be(ManualReminderStatus.Sent);
        reminder.FailureReason.Should().BeNull();
    }

    [Fact]
    public async Task SendAsync_ManualEmailOff_SmsAllowanceUsed_NoEmailInstead_MarksNotSentClientEmailOptOut()
    {
        Guid studioId = Guid.NewGuid();
        Guid userId = Guid.NewGuid();
        (Guid reminderId, _) = await SeedReminder(studioId, clientId: Guid.NewGuid(), clientUserId: userId);
        await SeedPreference(userId, studioId, NotificationType.ManualReminder, enabled: false);
        await SeedSmsPlan(studioId, maxSms: 0, smsSentThisMonth: 0, addStudio: true);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSutWithRealAllowance(db).SendAsync(reminderId);

        await _notifications.DidNotReceiveWithAnyArgs().SendSmsAsync(default!, default!, default);
        await _notifications.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);

        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        ManualReminder reminder = await verify.ManualReminders.SingleAsync(m => m.Id == reminderId);
        reminder.Status.Should().Be(ManualReminderStatus.Failed);
        reminder.FailureReason.Should().Be(ManualReminderFailureReason.ClientEmailOptOut);
        reminder.SentAt.Should().NotBeNull();
        (await verify.NotificationLogs.CountAsync()).Should().Be(0, "nothing was sent");
        await _realtime.DidNotReceiveWithAnyArgs().NotifyStudioAsync(default, default!, default!, default);
    }

    [Fact]
    public async Task SendAsync_BothEmailsOff_SmsAllowanceUsed_MarksNotSentClientEmailOptOut()
    {
        Guid studioId = Guid.NewGuid();
        Guid userId = Guid.NewGuid();
        (Guid reminderId, _) = await SeedReminder(studioId, clientId: Guid.NewGuid(), clientUserId: userId);
        await SeedPreference(userId, studioId, NotificationType.AppointmentReminder, enabled: false);
        await SeedPreference(userId, studioId, NotificationType.ManualReminder, enabled: false);
        await SeedSmsPlan(studioId, maxSms: 0, smsSentThisMonth: 0, addStudio: true);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSutWithRealAllowance(db).SendAsync(reminderId);

        await _notifications.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        (await verify.ManualReminders.SingleAsync(m => m.Id == reminderId)).FailureReason
            .Should().Be(ManualReminderFailureReason.ClientEmailOptOut);
    }

    [Fact]
    public async Task SendAsync_OnlyAutomaticEmailOff_SmsAllowanceUsed_ManualEmailStillGoes_Sent()
    {
        Guid studioId = Guid.NewGuid();
        Guid userId = Guid.NewGuid();
        (Guid reminderId, _) = await SeedReminder(studioId, clientId: Guid.NewGuid(), clientUserId: userId);
        await SeedPreference(userId, studioId, NotificationType.AppointmentReminder, enabled: false);
        await SeedSmsPlan(studioId, maxSms: 0, smsSentThisMonth: 0, addStudio: true);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSutWithRealAllowance(db).SendAsync(reminderId);

        await _notifications.Received(1).SendEmailAsync(
            Arg.Any<string>(), "Reminder from Test Studio (SMS allowance used)", Arg.Any<string>(), Arg.Any<CancellationToken>());
        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        (await verify.ManualReminders.SingleAsync(m => m.Id == reminderId)).Status.Should().Be(ManualReminderStatus.Sent);
    }

    [Fact]
    public async Task SendAsync_ManualEmailStoredOn_SmsAllowanceUsed_EmailGoes_WithThePreferenceLink()
    {
        Guid studioId = Guid.NewGuid();
        Guid userId = Guid.NewGuid();
        Guid clientId = Guid.NewGuid();
        (Guid reminderId, _) = await SeedReminder(studioId, clientId: clientId, clientUserId: userId);
        await SeedPreference(userId, studioId, NotificationType.ManualReminder, enabled: true);
        await SeedSmsPlan(studioId, maxSms: 0, smsSentThisMonth: 0, addStudio: true);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSutWithRealAllowance(db).SendAsync(reminderId);

        await _notifications.Received(1).SendEmailAsync(
            Arg.Any<string>(), Arg.Any<string>(),
            Arg.Is<string>(b => b.Contains($"href=\"https://app.example.test/email-preferences#t=pref-{clientId:N}-{studioId:N}\"")),
            Arg.Any<CancellationToken>());
        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        ManualReminder reminder = await verify.ManualReminders.SingleAsync(m => m.Id == reminderId);
        reminder.Status.Should().Be(ManualReminderStatus.Sent);
        reminder.FailureReason.Should().BeNull();
    }

    [Fact]
    public async Task SendAsync_ClientWithNoAccount_SmsAllowanceUsed_EmailGoes_WithThePreferenceLinkToo()
    {
        Guid studioId = Guid.NewGuid();
        Guid clientId = Guid.NewGuid();
        (Guid reminderId, _) = await SeedReminder(studioId, clientId: clientId);
        await SeedSmsPlan(studioId, maxSms: 0, smsSentThisMonth: 0, addStudio: true);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSutWithRealAllowance(db).SendAsync(reminderId);

        await _notifications.Received(1).SendEmailAsync(
            Arg.Any<string>(), Arg.Any<string>(),
            Arg.Is<string>(b => b.Contains($"href=\"https://app.example.test/email-preferences#t=pref-{clientId:N}-{studioId:N}\"")),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendAsync_ManualEmailOffAtAnotherStudio_SmsAllowanceUsed_EmailStillGoesHere()
    {
        Guid studioId = Guid.NewGuid();
        Guid userId = Guid.NewGuid();
        (Guid reminderId, _) = await SeedReminder(studioId, clientId: Guid.NewGuid(), clientUserId: userId);
        await SeedPreference(userId, Guid.NewGuid(), NotificationType.ManualReminder, enabled: false);
        await SeedSmsPlan(studioId, maxSms: 0, smsSentThisMonth: 0, addStudio: true);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSutWithRealAllowance(db).SendAsync(reminderId);

        await _notifications.Received(1).SendEmailAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    private async Task<(Guid ReminderId, Guid StudioId)> SeedReminder(
        Guid studioId,
        Action<ManualReminder>? configure = null,
        Guid? appointmentId = null,
        Guid? clientId = null,
        bool clientOptedOut = false,
        AppointmentStatus? appointmentStatus = null,
        Guid? clientUserId = null)
    {
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);

        Artist artist = new() { StudioId = studioId, FirstName = "Jo", LastName = "Artist", Email = $"{Guid.NewGuid()}@a.com" };
        ctx.Artists.Add(artist);
        await ctx.SaveChangesAsync();

        Guid? resolvedClientId = clientId;
        Guid? resolvedAppointmentId = appointmentId;

        if (clientId is null && appointmentStatus is not null)
        {
            Client client = new()
            {
                StudioId = studioId,
                FirstName = "Ana",
                LastName = "Silva",
                Email = $"{Guid.NewGuid()}@c.com",
                Phone = "+351910000001",
                SmsOptOut = clientOptedOut
            };
            ctx.Clients.Add(client);
            await ctx.SaveChangesAsync();
            resolvedClientId = client.Id;

            Appointment appointment = new()
            {
                StudioId = studioId,
                ArtistId = artist.Id,
                ClientId = client.Id,
                Date = DateTime.UtcNow.AddDays(1),
                EndDate = DateTime.UtcNow.AddDays(1).AddHours(2),
                DurationMinutes = 120,
                Status = appointmentStatus.Value,
                DepositStatus = DepositStatus.Paid
            };
            ctx.Appointments.Add(appointment);
            await ctx.SaveChangesAsync();
            resolvedAppointmentId = appointment.Id;
        }
        else if (clientId is not null)
        {
            Client client = new()
            {
                StudioId = studioId,
                Id = clientId.Value,
                FirstName = "Ana",
                LastName = "Silva",
                Email = $"{Guid.NewGuid()}@c.com",
                Phone = "+351910000001",
                SmsOptOut = clientOptedOut,
                UserId = clientUserId,
            };
            ctx.Clients.Add(client);
            await ctx.SaveChangesAsync();
        }

        ManualReminder reminder = new()
        {
            StudioId = studioId,
            ArtistId = artist.Id,
            AppointmentId = resolvedAppointmentId,
            ClientId = resolvedClientId,
            RecipientName = "Walk-in",
            RecipientPhone = "+351900000000",
            ScheduledFor = DateTime.UtcNow,
            Status = ManualReminderStatus.Scheduled
        };
        configure?.Invoke(reminder);
        ctx.ManualReminders.Add(reminder);
        await ctx.SaveChangesAsync();

        return (reminder.Id, studioId);
    }

    [Fact]
    public async Task SendAsync_ReminderNotFound_LogsWarningAndReturns()
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);

        Func<Task> act = () => CreateSut(db).SendAsync(Guid.NewGuid());

        await act.Should().NotThrowAsync();
        await _notifications.DidNotReceive().SendSmsAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendAsync_AlreadyCancelled_SkipsSend()
    {
        Guid studioId = Guid.NewGuid();
        (Guid reminderId, _) = await SeedReminder(studioId, r => r.Status = ManualReminderStatus.Cancelled);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).SendAsync(reminderId);

        await _notifications.DidNotReceive().SendSmsAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendAsync_LinkedAppointmentCancelledSinceScheduling_SkipsSendAndMarksCancelled()
    {
        Guid studioId = Guid.NewGuid();
        (Guid reminderId, _) = await SeedReminder(studioId, appointmentStatus: AppointmentStatus.Cancelled);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).SendAsync(reminderId);

        await _notifications.DidNotReceive().SendSmsAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());

        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        ManualReminder reminder = await verify.ManualReminders.SingleAsync(m => m.Id == reminderId);
        reminder.Status.Should().Be(ManualReminderStatus.Cancelled);
    }

    [Fact]
    public async Task SendAsync_ClientOptedOut_MarksFailedWithoutSending()
    {
        Guid studioId = Guid.NewGuid();
        (Guid reminderId, _) = await SeedReminder(studioId, clientId: Guid.NewGuid(), clientOptedOut: true);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).SendAsync(reminderId);

        await _notifications.DidNotReceive().SendSmsAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());

        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        ManualReminder reminder = await verify.ManualReminders.SingleAsync(m => m.Id == reminderId);
        reminder.Status.Should().Be(ManualReminderStatus.Failed);
        reminder.FailureReason.Should().Be(ManualReminderFailureReason.SmsOptOut);
    }

    [Fact]
    public async Task SendAsync_NoClientLinked_WritesExternalContactRecipientType()
    {
        Guid studioId = Guid.NewGuid();
        (Guid reminderId, _) = await SeedReminder(studioId);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).SendAsync(reminderId);

        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        NotificationLog log = await verify.NotificationLogs.SingleAsync();
        log.RecipientType.Should().Be(NotificationRecipientType.ExternalContact);
        log.RecipientId.Should().BeNull();
    }

    [Fact]
    public async Task SendAsync_ClientLinked_WritesClientRecipientType()
    {
        Guid studioId = Guid.NewGuid();
        Guid clientId = Guid.NewGuid();
        (Guid reminderId, _) = await SeedReminder(studioId, clientId: clientId);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).SendAsync(reminderId);

        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        NotificationLog log = await verify.NotificationLogs.SingleAsync();
        log.RecipientType.Should().Be(NotificationRecipientType.Client);
        log.RecipientId.Should().Be(clientId);
    }

    [Fact]
    public async Task SendAsync_SmsSucceeds_MarksSentAndWritesSuccessLog()
    {
        Guid studioId = Guid.NewGuid();
        (Guid reminderId, _) = await SeedReminder(studioId);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).SendAsync(reminderId);

        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        ManualReminder reminder = await verify.ManualReminders.SingleAsync(m => m.Id == reminderId);
        reminder.Status.Should().Be(ManualReminderStatus.Sent);
        reminder.FailureReason.Should().BeNull();
        reminder.SentAt.Should().NotBeNull();

        NotificationLog log = await verify.NotificationLogs.SingleAsync();
        log.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task SendAsync_SmsThrows_MarksFailedAndWritesFailureLog()
    {
        Guid studioId = Guid.NewGuid();
        (Guid reminderId, _) = await SeedReminder(studioId);

        _notifications.SendSmsAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                      .ThrowsAsync(new InvalidOperationException("Twilio error"));

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).SendAsync(reminderId);

        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        ManualReminder reminder = await verify.ManualReminders.SingleAsync(m => m.Id == reminderId);
        reminder.Status.Should().Be(ManualReminderStatus.Failed);
        reminder.FailureReason.Should().Be(ManualReminderFailureReason.ProviderError);

        NotificationLog log = await verify.NotificationLogs.SingleAsync();
        log.IsSuccess.Should().BeFalse();
    }

    [Fact]
    public async Task SendAsync_ValidReminder_PushesNotificationReceivedEvent()
    {
        Guid studioId = Guid.NewGuid();
        (Guid reminderId, _) = await SeedReminder(studioId);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).SendAsync(reminderId);

        await _realtime.Received(1).NotifyStudioAsync(
            studioId, "NotificationReceived", Arg.Any<object>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendAsync_ValidReminder_SetsSendAttemptedAt()
    {
        Guid studioId = Guid.NewGuid();
        (Guid reminderId, _) = await SeedReminder(studioId);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).SendAsync(reminderId);

        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        ManualReminder reminder = await verify.ManualReminders.SingleAsync(m => m.Id == reminderId);
        reminder.SendAttemptedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task SendAsync_RetryAfterPriorSendAttempt_DoesNotResendAndMarksFailed()
    {
        // A prior attempt already claimed this reminder (set SendAttemptedAt) but never
        // reached the final status-write — mirrors a Hangfire retry after a crash between
        // the SMS send and the post-send save.
        Guid studioId = Guid.NewGuid();
        (Guid reminderId, _) = await SeedReminder(studioId,
            r => r.SendAttemptedAt = DateTime.UtcNow.AddMinutes(-5));

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).SendAsync(reminderId);

        await _notifications.DidNotReceive().SendSmsAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());

        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        ManualReminder reminder = await verify.ManualReminders.SingleAsync(m => m.Id == reminderId);
        reminder.Status.Should().Be(ManualReminderStatus.Failed);
        reminder.FailureReason.Should().Be(ManualReminderFailureReason.UnknownOutcome);
    }

    [Fact]
    public async Task SendAsync_RetiredNotificationsCap_NoLongerBlocks_R5()
    {
        Guid studioId = Guid.NewGuid();
        (Guid reminderId, _) = await SeedReminder(studioId);

        await using (AppDbContext setup = fixture.CreateDbContext(Guid.Empty))
        {
            Plan plan = new() { Name = "Starter", MaxNotificationsPerMonth = 1 };
            setup.Plans.Add(plan);
            setup.Studios.Add(new Studio
            {
                Id = studioId,
                Name = "Test Studio",
                Slug = $"test-studio-{Guid.NewGuid()}",
                OwnerEmail = "owner@test.com",
            });
            setup.Subscriptions.Add(new Subscription
            {
                StudioId = studioId,
                PlanId = plan.Id,
                Status = SubscriptionStatus.Active,
                CurrentPeriodEnd = DateTime.UtcNow.AddDays(30),
                GracePeriodEnd = DateTime.UtcNow.AddDays(37),
            });
            // At the old notifications cap (MaxNotificationsPerMonth = 1): retired in W3, so it no longer blocks.
            setup.NotificationLogs.Add(new NotificationLog
            {
                StudioId = studioId,
                RecipientType = NotificationRecipientType.ExternalContact,
                Channel = NotificationChannel.Sms,
                Body = "Existing notification counted toward this month's cap.",
                SentAt = DateTime.UtcNow,
                IsSuccess = true,
            });
            await setup.SaveChangesAsync();
        }

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).SendAsync(reminderId);

        await _notifications.Received(1).SendSmsAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());

        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        ManualReminder reminder = await verify.ManualReminders.SingleAsync(m => m.Id == reminderId);
        reminder.Status.Should().Be(ManualReminderStatus.Sent);
        reminder.FailureReason.Should().BeNull();
    }

    [Fact]
    public async Task SendAsync_DefaultTextShowsTheAppointmentInTheStudiosLocalTime_NotUtc()
    {
        Guid studioId = Guid.NewGuid();
        (Guid reminderId, _) = await SeedReminder(studioId, appointmentStatus: AppointmentStatus.Confirmed);

        await using (AppDbContext setup = fixture.CreateDbContext(Guid.Empty))
        {
            setup.Studios.Add(new Studio
            {
                Id = studioId,
                Name = "TZ Studio",
                Slug = $"tz-studio-{Guid.NewGuid()}",
                OwnerEmail = "owner@test.com",
                Timezone = "Europe/Paris",
            });
            Appointment appointment = await setup.Appointments.IgnoreQueryFilters().SingleAsync(a => a.StudioId == studioId);
            appointment.Date = new DateTime(2026, 10, 23, 14, 0, 0, DateTimeKind.Utc); // 16:00 in Paris (CEST)
            appointment.EndDate = appointment.Date.AddHours(2);
            await setup.SaveChangesAsync();
        }

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).SendAsync(reminderId);

        await _notifications.Received(1).SendSmsAsync(
            Arg.Any<string>(),
            Arg.Is<string>(s => s.Contains("your appointment is Fri 23 Oct at 16:00.")),
            Arg.Any<CancellationToken>());
    }
}
