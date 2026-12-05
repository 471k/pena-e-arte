using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

[Collection("Database")]
public class AppointmentReminderJobTests(DatabaseFixture fixture)
{
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly IRealtimeNotifier _realtime = Substitute.For<IRealtimeNotifier>();

    private AppointmentReminderJob CreateSut(AppDbContext db) =>
        new(_notifications, db, _realtime, new UnlimitedSmsAllowance(), NullLogger<AppointmentReminderJob>.Instance);

    private AppointmentReminderJob CreateSutWithRealAllowance(AppDbContext db) =>
        new(_notifications, db, _realtime, RealAllowance(db), NullLogger<AppointmentReminderJob>.Instance);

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
    public async Task SendReminderAsync_UnderTheSmsAllowance_SendsSmsAndEmail()
    {
        (Guid appointmentId, Guid studioId) = await SeedAppointmentWithClient(withPhone: true);
        await SeedSmsPlan(studioId, maxSms: 120, smsSentThisMonth: 119, addStudio: true);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSutWithRealAllowance(db).SendReminderAsync(appointmentId, "24h");

        await _notifications.Received(1).SendSmsAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _notifications.Received(1).SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendReminderAsync_SmsAllowanceUsed_SendsOnlyTheEmail_NoSecondEmail()
    {
        (Guid appointmentId, Guid studioId) = await SeedAppointmentWithClient(withPhone: true);
        await SeedSmsPlan(studioId, maxSms: 120, smsSentThisMonth: 120, addStudio: true);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSutWithRealAllowance(db).SendReminderAsync(appointmentId, "24h");

        await _notifications.DidNotReceiveWithAnyArgs().SendSmsAsync(default!, default!, default);
        await _notifications.Received(1).SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());

        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        (await verify.NotificationLogs.CountAsync(n => n.Channel == NotificationChannel.Sms)).Should().Be(120);
        (await verify.NotificationLogs.CountAsync(n => n.Channel == NotificationChannel.Email)).Should().Be(1);
    }

    [Fact]
    public async Task SendReminderAsync_AppointmentWithNote_NeitherEmailNorSmsRepeatsIt()
    {
        // Option B (5 Dec 2026): the client's reminder doesn't echo the booking note (it may hold health details).
        (Guid appointmentId, _) = await SeedAppointmentWithClient(withPhone: true, notes: "BOOKING-NOTE-9c2e allergic to latex");
        List<string> bodies = [];
        _notifications
            .When(n => n.SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()))
            .Do(call => bodies.Add(call.ArgAt<string>(2)));
        _notifications
            .When(n => n.SendSmsAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()))
            .Do(call => bodies.Add(call.ArgAt<string>(1)));

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).SendReminderAsync(appointmentId, "48h");

        bodies.Should().HaveCount(2);
        bodies.Should().OnlyContain(b => !b.Contains("BOOKING-NOTE-9c2e") && !b.Contains("Notes:"));
    }

    [Fact]
    public async Task SendReminderAsync_ValidAppointment_SendsEmail()
    {
        (Guid appointmentId, _) = await SeedAppointmentWithClient(withPhone: false);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).SendReminderAsync(appointmentId, "48h");

        await _notifications.Received(1)
            .SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendReminderAsync_ClientHasPhone_SendsSmsAndEmail()
    {
        (Guid appointmentId, _) = await SeedAppointmentWithClient(withPhone: true);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).SendReminderAsync(appointmentId, "48h");

        await _notifications.Received(1).SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _notifications.Received(1).SendSmsAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendReminderAsync_ClientHasNoPhone_DoesNotSendSms()
    {
        (Guid appointmentId, _) = await SeedAppointmentWithClient(withPhone: false);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).SendReminderAsync(appointmentId, "48h");

        await _notifications.DidNotReceive().SendSmsAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendReminderAsync_ValidAppointment_WritesEmailNotificationLog()
    {
        (Guid appointmentId, Guid studioId) = await SeedAppointmentWithClient(withPhone: false);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).SendReminderAsync(appointmentId, "48h");

        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        NotificationLog? log = await verify.NotificationLogs
            .FirstOrDefaultAsync(n => n.Channel == NotificationChannel.Email);
        log.Should().NotBeNull();
        log!.IsSuccess.Should().BeTrue();
        log.RecipientType.Should().Be(NotificationRecipientType.Client);
    }

    [Fact]
    public async Task SendReminderAsync_EmailFails_WritesFailedLog()
    {
        (Guid appointmentId, Guid studioId) = await SeedAppointmentWithClient(withPhone: false);

        _notifications.SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                      .ThrowsAsync(new InvalidOperationException("SMTP error"));

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).SendReminderAsync(appointmentId, "48h");

        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        NotificationLog? log = await verify.NotificationLogs
            .FirstOrDefaultAsync(n => n.Channel == NotificationChannel.Email);
        log.Should().NotBeNull();
        log!.IsSuccess.Should().BeFalse();
    }

    [Fact]
    public async Task SendReminderAsync_UnknownAppointmentId_DoesNotSendOrThrow()
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);

        Func<Task> act = () => CreateSut(db).SendReminderAsync(Guid.NewGuid(), "48h");

        await act.Should().NotThrowAsync();
        await _notifications.DidNotReceive().SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendReminderAsync_CancelledAppointment_DoesNotSendEmail()
    {
        (Guid appointmentId, _) = await SeedAppointmentWithClient(withPhone: false, status: AppointmentStatus.Cancelled);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).SendReminderAsync(appointmentId, "24h");

        await _notifications.DidNotReceive()
            .SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendReminderAsync_Subject_Contains48hForType48h()
    {
        (Guid appointmentId, _) = await SeedAppointmentWithClient(withPhone: false);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).SendReminderAsync(appointmentId, "48h");

        await _notifications.Received(1).SendEmailAsync(
            Arg.Any<string>(),
            Arg.Is<string>(s => s.Contains("Reminder")),
            Arg.Any<string>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendReminderAsync_ValidAppointment_PushesNotificationReceivedEvent()
    {
        (Guid appointmentId, Guid studioId) = await SeedAppointmentWithClient(withPhone: false);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).SendReminderAsync(appointmentId, "48h");

        await _realtime.Received(1).NotifyStudioAsync(
            studioId, "NotificationReceived", Arg.Any<object>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendReminderAsync_ClientHasPhone_PushesNotificationReceivedTwice()
    {
        (Guid appointmentId, Guid studioId) = await SeedAppointmentWithClient(withPhone: true);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).SendReminderAsync(appointmentId, "48h");

        await _realtime.Received(2).NotifyStudioAsync(
            studioId, "NotificationReceived", Arg.Any<object>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendReminderAsync_ValidAppointment_PushesRecipientNameResolvedFromClient()
    {
        (Guid appointmentId, Guid studioId) = await SeedAppointmentWithClient(withPhone: false);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).SendReminderAsync(appointmentId, "48h");

        await _realtime.Received(1).NotifyStudioAsync(
            studioId, "NotificationReceived",
            Arg.Is<NotificationLogResponse>(r => r.RecipientName == "Ana Silva"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendReminderAsync_EmailAndSmsShowTheStudiosLocalTime_NotUtc()
    {
        // 14:00 UTC on 23 Oct 2026 is 16:00 in Paris (CEST) — the reminder printed 14:00 until 2026-10-21.
        (Guid appointmentId, _) = await SeedAppointmentWithClient(
            withPhone: true, timezone: "Europe/Paris", date: new DateTime(2026, 10, 23, 14, 0, 0, DateTimeKind.Utc));

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).SendReminderAsync(appointmentId, "24h");

        await _notifications.Received(1).SendEmailAsync(
            Arg.Any<string>(),
            "Appointment Reminder — Fri, 23 Oct 2026 at 16:00",
            Arg.Is<string>(b => b.Contains("Friday, 23 October 2026 at 16:00")),
            Arg.Any<CancellationToken>());
        await _notifications.Received(1).SendSmsAsync(
            Arg.Any<string>(),
            Arg.Is<string>(s => s.Contains("Fri 23 Oct at 16:00")),
            Arg.Any<CancellationToken>());
    }

    private async Task<(Guid AppointmentId, Guid StudioId)> SeedAppointmentWithClient(
        bool withPhone,
        AppointmentStatus status = AppointmentStatus.Pending,
        string? timezone = null,
        DateTime? date = null,
        string? notes = null)
    {
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);

        Guid studioId = Guid.NewGuid();
        if (timezone is not null)
        {
            ctx.Studios.Add(new Studio
            {
                Id = studioId,
                Name = "Reminder TZ Studio",
                Slug = $"reminder-tz-{studioId:N}",
                OwnerEmail = "owner@example.com",
                Timezone = timezone,
            });
            await ctx.SaveChangesAsync();
        }

        Client client = new()
        {
            StudioId = studioId,
            FirstName = "Ana",
            LastName = "Silva",
            Email = "ana@example.com",
            Phone = withPhone ? "+351910000001" : null
        };
        ctx.Clients.Add(client);
        await ctx.SaveChangesAsync();

        Artist artist = new()
        {
            StudioId = studioId,
            FirstName = "João",
            LastName = "Artista",
            Email = "joao@example.com"
        };
        ctx.Artists.Add(artist);
        await ctx.SaveChangesAsync();

        Appointment appointment = new()
        {
            StudioId = studioId,
            ArtistId = artist.Id,
            ClientId = client.Id,
            Date = date ?? DateTime.UtcNow.AddDays(2),
            EndDate = (date ?? DateTime.UtcNow.AddDays(2)).AddHours(2),
            DurationMinutes = 120,
            Status = status,
            DepositStatus = DepositStatus.Paid,
            DepositAmount = 50m,
            Notes = notes
        };
        ctx.Appointments.Add(appointment);
        await ctx.SaveChangesAsync();

        return (appointment.Id, studioId);
    }
}
