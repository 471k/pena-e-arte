using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pena_e_Arte.Application.Appointments.Commands;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Appointments;

/// <summary>W3 path 3 (appointment confirmed) end to end with the real SmsAllowance: under the allowance the SMS goes;
/// at it, the client gets only the email the event already sends, or (email switched off) the email instead.</summary>
public class SendAppointmentConfirmationSmsAllowanceTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly IEmailRenderer _emailRenderer = Substitute.For<IEmailRenderer>();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly IDistributedCache _cache = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));

    public SendAppointmentConfirmationSmsAllowanceTests() =>
        _emailRenderer.RenderAppointmentConfirmation(
                Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<int>(), Arg.Any<string?>(), Arg.Any<bool>())
            .Returns("<html>confirmation</html>");

    private sealed class SmsOnlyPreferences : INotificationPreferenceService
    {
        public Task<bool> IsEnabledAsync(Guid studioId, NotificationType type, NotificationChannel channel, CancellationToken ct)
            => Task.FromResult(channel == NotificationChannel.Sms);
    }

    private SendAppointmentConfirmationHandler CreateSut(INotificationPreferenceService? prefs = null) =>
        new(_db, _emailRenderer, _notifications, prefs ?? new AlwaysEnabledNotificationPreferences(),
            new SmsAllowance(_db, _notifications, _cache, TimeProvider.System, NullLogger<SmsAllowance>.Instance),
            Substitute.For<IRealtimeNotifier>(), NullLogger<SendAppointmentConfirmationHandler>.Instance);

    private async Task<(Guid AppointmentId, Guid StudioId)> Seed(int? maxSms, int smsSentThisMonth)
    {
        Studio studio = new() { Name = "Test Studio", Slug = $"s-{Guid.NewGuid():N}", City = "Tirana" };
        _db.Studios.Add(studio);
        Plan plan = new() { Id = Guid.NewGuid(), Name = "P", YearlyDiscountPercent = 0, MaxSmsPerMonth = maxSms };
        _db.Plans.Add(plan);
        _db.Subscriptions.Add(new Subscription
        {
            StudioId = studio.Id,
            PlanId = plan.Id,
            Status = SubscriptionStatus.Active,
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(30),
            GracePeriodEnd = DateTime.UtcNow.AddDays(37),
        });
        Client client = new()
        {
            StudioId = studio.Id,
            FirstName = "Ana",
            LastName = "Silva",
            Email = "ana@example.com",
            Phone = "+355690000000",
        };
        _db.Clients.Add(client);
        Appointment appointment = new()
        {
            StudioId = studio.Id,
            ArtistId = Guid.NewGuid(),
            ClientId = client.Id,
            Client = client,
            Date = DateTime.UtcNow.AddDays(3),
            EndDate = DateTime.UtcNow.AddDays(3).AddHours(2),
            DurationMinutes = 120,
            Status = AppointmentStatus.Confirmed,
        };
        _db.Appointments.Add(appointment);
        for (int i = 0; i < smsSentThisMonth; i++)
            _db.NotificationLogs.Add(new NotificationLog
            {
                StudioId = studio.Id,
                RecipientType = NotificationRecipientType.Client,
                Channel = NotificationChannel.Sms,
                Body = "earlier",
                IsSuccess = true,
            });
        await _db.SaveChangesAsync();
        return (appointment.Id, studio.Id);
    }

    private int SmsRows(Guid studioId) =>
        _db.NotificationLogs.Count(n => n.StudioId == studioId && n.Channel == NotificationChannel.Sms);

    [Fact]
    public async Task UnderTheAllowance_SendsTheSms()
    {
        (Guid appointmentId, Guid studioId) = await Seed(maxSms: 50, smsSentThisMonth: 49);

        await CreateSut().Handle(new SendAppointmentConfirmationCommand(appointmentId), default);

        await _notifications.Received(1).SendSmsAsync("+355690000000", Arg.Any<string>(), Arg.Any<CancellationToken>());
        SmsRows(studioId).Should().Be(50);
    }

    [Fact]
    public async Task AtTheAllowance_WithEmailOn_SendsOnlyTheEmail()
    {
        (Guid appointmentId, Guid studioId) = await Seed(maxSms: 50, smsSentThisMonth: 50);

        await CreateSut().Handle(new SendAppointmentConfirmationCommand(appointmentId), default);

        await _notifications.DidNotReceiveWithAnyArgs().SendSmsAsync(default!, default!, default);
        await _notifications.Received(1).SendEmailAsync(
            "ana@example.com", Arg.Is<string>(s => !s.Contains("SMS allowance")), Arg.Any<string>(), Arg.Any<CancellationToken>());
        SmsRows(studioId).Should().Be(50, "no SMS row is written for an SMS that was not sent");
    }

    [Fact]
    public async Task FreePlan_WithEmailOff_SendsTheEmailInstead()
    {
        (Guid appointmentId, Guid studioId) = await Seed(maxSms: 0, smsSentThisMonth: 0);

        await CreateSut(new SmsOnlyPreferences()).Handle(new SendAppointmentConfirmationCommand(appointmentId), default);

        await _notifications.DidNotReceiveWithAnyArgs().SendSmsAsync(default!, default!, default);
        await _notifications.Received(1).SendEmailAsync(
            "ana@example.com", Arg.Is<string>(s => s.EndsWith(" (SMS allowance used)")), "<html>confirmation</html>",
            Arg.Any<CancellationToken>());
        NotificationLog log = _db.NotificationLogs.Single(n => n.StudioId == studioId);
        log.Channel.Should().Be(NotificationChannel.Email);
        log.AppointmentId.Should().Be(appointmentId);
    }
}
