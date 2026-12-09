using FluentAssertions;
using Pena_e_Arte.Application.Notifications;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Notifications;

public class ClientReminderEmailsTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _studioId = Guid.NewGuid();

    private async Task SeedAsync(Guid userId, Guid studioId, NotificationType type, NotificationChannel channel, bool enabled)
    {
        _db.ClientNotificationPreferences.Add(new ClientNotificationPreference
        {
            UserId = userId,
            StudioId = studioId,
            Type = type,
            Channel = channel,
            IsEnabled = enabled,
        });
        await _db.SaveChangesAsync();
    }

    [Theory]
    [InlineData(NotificationType.AppointmentReminder)]
    [InlineData(NotificationType.ManualReminder)]
    public async Task IsOnAsync_NoPreferenceRow_IsOn(NotificationType type)
    {
        (await ClientReminderEmails.IsOnAsync(_db, _userId, _studioId, type, default)).Should().BeTrue();
    }

    [Fact]
    public async Task IsOnAsync_ClientWithNoAccount_IsOn_EvenIfSomeRowSaysOff()
    {
        await SeedAsync(_userId, _studioId, NotificationType.AppointmentReminder, NotificationChannel.Email, enabled: false);

        (await ClientReminderEmails.IsOnAsync(_db, null, _studioId, NotificationType.AppointmentReminder, default))
            .Should().BeTrue();
    }

    [Fact]
    public async Task IsOnAsync_TurnedOff_IsOff()
    {
        await SeedAsync(_userId, _studioId, NotificationType.AppointmentReminder, NotificationChannel.Email, enabled: false);

        (await ClientReminderEmails.IsOnAsync(_db, _userId, _studioId, NotificationType.AppointmentReminder, default))
            .Should().BeFalse();
    }

    [Fact]
    public async Task IsOnAsync_StoredOn_IsOn()
    {
        await SeedAsync(_userId, _studioId, NotificationType.ManualReminder, NotificationChannel.Email, enabled: true);

        (await ClientReminderEmails.IsOnAsync(_db, _userId, _studioId, NotificationType.ManualReminder, default))
            .Should().BeTrue();
    }

    [Fact]
    public async Task IsOnAsync_AutomaticOff_DoesNotTurnManualOff_AndTheOtherWayRound()
    {
        await SeedAsync(_userId, _studioId, NotificationType.AppointmentReminder, NotificationChannel.Email, enabled: false);
        Guid otherUser = Guid.NewGuid();
        await SeedAsync(otherUser, _studioId, NotificationType.ManualReminder, NotificationChannel.Email, enabled: false);

        (await ClientReminderEmails.IsOnAsync(_db, _userId, _studioId, NotificationType.ManualReminder, default))
            .Should().BeTrue();
        (await ClientReminderEmails.IsOnAsync(_db, otherUser, _studioId, NotificationType.AppointmentReminder, default))
            .Should().BeTrue();
    }

    [Fact]
    public async Task IsOnAsync_TurnedOffAtAnotherStudio_IsOnHere()
    {
        await SeedAsync(_userId, Guid.NewGuid(), NotificationType.AppointmentReminder, NotificationChannel.Email, enabled: false);

        (await ClientReminderEmails.IsOnAsync(_db, _userId, _studioId, NotificationType.AppointmentReminder, default))
            .Should().BeTrue();
    }

    [Fact]
    public async Task IsOnAsync_AnotherClientTurnedOff_IsOnForThisClient()
    {
        await SeedAsync(Guid.NewGuid(), _studioId, NotificationType.AppointmentReminder, NotificationChannel.Email, enabled: false);

        (await ClientReminderEmails.IsOnAsync(_db, _userId, _studioId, NotificationType.AppointmentReminder, default))
            .Should().BeTrue();
    }

    [Fact]
    public async Task IsOnAsync_OnlyAnSmsRowSaysOff_TheEmailIsStillOn()
    {
        await SeedAsync(_userId, _studioId, NotificationType.AppointmentReminder, NotificationChannel.Sms, enabled: false);

        (await ClientReminderEmails.IsOnAsync(_db, _userId, _studioId, NotificationType.AppointmentReminder, default))
            .Should().BeTrue();
    }

    [Theory]
    [InlineData("https://tattooos.co")]
    [InlineData("https://tattooos.co/")]
    public void PreferencesUrl_IsMyStudiosWithTheStudioSheetOpen(string baseUrl)
    {
        Guid studioId = Guid.Parse("4f1c2d3e-0000-4000-8000-000000000001");

        ClientReminderEmails.PreferencesUrl(baseUrl, studioId)
            .Should().Be("https://tattooos.co/my-studios?notifications=4f1c2d3e-0000-4000-8000-000000000001");
    }

    [Fact]
    public void FooterHtml_ClientWithAccount_LinksToTheSettings_OnTheConfiguredHost()
    {
        Guid studioId = Guid.NewGuid();

        string footer = ClientReminderEmails.FooterHtml("https://staging.example.test", studioId, hasAccount: true);

        footer.Should().Contain($"href=\"https://staging.example.test/my-studios?notifications={studioId}\"");
        footer.Should().Contain("Change your notification settings");
    }

    [Fact]
    public void FooterHtml_ClientWithNoAccount_IsEmpty()
    {
        ClientReminderEmails.FooterHtml("https://tattooos.co", Guid.NewGuid(), hasAccount: false).Should().BeEmpty();
    }
}
