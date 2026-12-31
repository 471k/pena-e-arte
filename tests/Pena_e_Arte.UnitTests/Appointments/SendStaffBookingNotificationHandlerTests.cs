using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Appointments.Commands;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Services.MailKit;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Appointments;

/// <summary>STAFF-BOOKING: who in the studio hears of an appointment staff booked. The other side, and never the person
/// who booked.</summary>
public class SendStaffBookingNotificationHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly INotificationPreferenceService _prefs = Substitute.For<INotificationPreferenceService>();
    private readonly IRealtimeNotifier _realtime = Substitute.For<IRealtimeNotifier>();
    private readonly Studio _studio = new() { Name = "Ink", Slug = "ink-bell", OwnerEmail = "owner@ink.test", Timezone = "Europe/Tirane" };
    private readonly Artist _artist;
    private readonly Appointment _appointment;

    public SendStaffBookingNotificationHandlerTests()
    {
        _prefs.IsEnabledAsync(default, default, default, default).ReturnsForAnyArgs(true);
        _artist = new Artist { StudioId = _studio.Id, UserId = Guid.NewGuid(), FirstName = "Ari", LastName = "Kola", Email = "ari@ink.test" };
        Client client = new() { StudioId = _studio.Id, FirstName = "Ana", LastName = "Silva", Email = "ana@c.test" };
        DateTime start = new(2027, 6, 15, 8, 0, 0, DateTimeKind.Utc); // 10:00 in Tirana
        _appointment = new Appointment
        {
            StudioId = _studio.Id,
            ArtistId = _artist.Id,
            Artist = _artist,
            ClientId = client.Id,
            Client = client,
            Date = start,
            EndDate = start.AddHours(2),
            DurationMinutes = 120,
            Status = AppointmentStatus.Confirmed,
        };
        _db.Studios.Add(_studio);
        _db.Appointments.Add(_appointment);
        _db.SaveChanges();
    }

    [Fact]
    public async Task TheOwnerBooked_TheArtistGetsAnEmail_AndAnEntryAtTheirBell()
    {
        await Send(FakeCurrentUser.Owner());

        await _notifications.Received(1).SendEmailAsync(
            "ari@ink.test", "New appointment with Ana Silva",
            Arg.Is<string>(b => b.Contains("Tuesday, 15 June 2027 at 10:00") && b.Contains("The appointment is confirmed.")),
            Arg.Any<CancellationToken>());
        NotificationLog entry = _db.NotificationLogs.Single();
        (entry.RecipientType, entry.RecipientId, entry.Channel, entry.IsSuccess)
            .Should().Be((NotificationRecipientType.Artist, (Guid?)_artist.Id, NotificationChannel.Email, true));
        await PushedTo("Ari Kola");
    }

    [Fact]
    public async Task AnArtistBooked_TheOwnerGetsAnEntryAtTheBell_AndNoEmail()
    {
        await Send(new FakeCurrentUser(_artist.UserId!.Value, "artist"));

        _notifications.ReceivedCalls().Should().BeEmpty();
        NotificationLog entry = _db.NotificationLogs.Single();
        (entry.RecipientType, entry.RecipientId, entry.Channel)
            .Should().Be((NotificationRecipientType.Studio, (Guid?)_studio.Id, NotificationChannel.InApp));
        entry.Subject.Should().Be("Ari Kola booked Ana Silva");
        entry.Body.Should().Be("Tuesday, 15 June 2027 at 10:00, 120 minutes. The appointment is confirmed.");
        await PushedTo("Ink");
    }

    [Fact]
    public async Task AnOwnerWhoIsTheArtist_IsToldNothing()
    {
        await Send(new FakeCurrentUser(_artist.UserId!.Value, "owner"));

        _notifications.ReceivedCalls().Should().BeEmpty();
        _db.NotificationLogs.Should().BeEmpty();
        _realtime.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task WithTheStudiosBookingEmailsSwitchedOff_NobodyGetsOne_ButBothEntriesStay()
    {
        _prefs.IsEnabledAsync(_studio.Id, NotificationType.AppointmentCreated, NotificationChannel.Email, Arg.Any<CancellationToken>()).Returns(false);

        await Send(FakeCurrentUser.Owner());
        NotificationLog entry = _db.NotificationLogs.Single();
        (entry.RecipientType, entry.RecipientId, entry.Channel)
            .Should().Be((NotificationRecipientType.Artist, (Guid?)_artist.Id, NotificationChannel.InApp));
        entry.Subject.Should().Be("New appointment with Ana Silva");
        entry.Body.Should().Be("Tuesday, 15 June 2027 at 10:00, 120 minutes. The appointment is confirmed.");
        await PushedTo("Ari Kola");

        await Send(new FakeCurrentUser(_artist.UserId!.Value, "artist"));
        _db.NotificationLogs.Should().HaveCount(2);
        _notifications.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task AnEmailThatFails_DoesNotFailTheBooking_AndTheEntrySaysSo()
    {
        _notifications.SendEmailAsync(default!, default!, default!, default).ReturnsForAnyArgs(Task.FromException(new InvalidOperationException("SMTP")));

        await Send(FakeCurrentUser.Owner());

        _db.NotificationLogs.Single().IsSuccess.Should().BeFalse();
    }

    private Task Send(ICurrentUser user) =>
        new SendStaffBookingNotificationHandler(_db, user, new EmailRenderer(), _notifications, _prefs, _realtime, TimeProvider.System,
                NullLogger<SendStaffBookingNotificationHandler>.Instance)
            .Handle(new SendStaffBookingNotificationCommand(_appointment.Id), default);

    private Task PushedTo(string recipient) => _realtime.Received(1).NotifyStudioAsync(
        _studio.Id, "NotificationReceived", Arg.Is<NotificationLogResponse>(r => r.RecipientName == recipient), Arg.Any<CancellationToken>());
}
