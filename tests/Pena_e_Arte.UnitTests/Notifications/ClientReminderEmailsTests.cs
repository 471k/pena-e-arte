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
    private readonly Guid _clientId = Guid.NewGuid();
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
        (await ClientReminderEmails.IsOnAsync(_db, _userId, _clientId, _studioId, type, default)).Should().BeTrue();
    }

    [Fact]
    public async Task IsOnAsync_ClientWithNoAccount_SomeoneElsesRowSaysOff_IsOn()
    {
        await SeedAsync(_userId, _studioId, NotificationType.AppointmentReminder, NotificationChannel.Email, enabled: false);

        (await ClientReminderEmails.IsOnAsync(_db, null, _clientId, _studioId, NotificationType.AppointmentReminder, default))
            .Should().BeTrue();
    }

    [Fact]
    public async Task IsOnAsync_ClientWithNoAccount_TurnedOffThroughTheLink_IsOff()
    {
        // OPT2: a client with no account keeps their rows under the Client row's id.
        await SeedAsync(_clientId, _studioId, NotificationType.AppointmentReminder, NotificationChannel.Email, enabled: false);

        (await ClientReminderEmails.IsOnAsync(_db, null, _clientId, _studioId, NotificationType.AppointmentReminder, default))
            .Should().BeFalse();
        (await ClientReminderEmails.IsOnAsync(_db, null, _clientId, _studioId, NotificationType.ManualReminder, default))
            .Should().BeTrue();
    }

    [Fact]
    public async Task IsOnAsync_ClientWhoGotAnAccountLater_KeepsWhatTheLinkStored_UntilTheAccountSaysOtherwise()
    {
        await SeedAsync(_clientId, _studioId, NotificationType.AppointmentReminder, NotificationChannel.Email, enabled: false);

        (await ClientReminderEmails.IsOnAsync(_db, _userId, _clientId, _studioId, NotificationType.AppointmentReminder, default))
            .Should().BeFalse("the row the link stored under the client id still counts");

        await SeedAsync(_userId, _studioId, NotificationType.AppointmentReminder, NotificationChannel.Email, enabled: true);

        (await ClientReminderEmails.IsOnAsync(_db, _userId, _clientId, _studioId, NotificationType.AppointmentReminder, default))
            .Should().BeTrue("the account's own row wins");
    }

    [Fact]
    public void PreferenceOwnerId_IsTheUserIdWhenThereIsOne_ElseTheClientId()
    {
        ClientReminderEmails.PreferenceOwnerId(_userId, _clientId).Should().Be(_userId);
        ClientReminderEmails.PreferenceOwnerId(null, _clientId).Should().Be(_clientId);
    }

    [Fact]
    public async Task IsOnAsync_TurnedOff_IsOff()
    {
        await SeedAsync(_userId, _studioId, NotificationType.AppointmentReminder, NotificationChannel.Email, enabled: false);

        (await ClientReminderEmails.IsOnAsync(_db, _userId, _clientId, _studioId, NotificationType.AppointmentReminder, default))
            .Should().BeFalse();
    }

    [Fact]
    public async Task IsOnAsync_StoredOn_IsOn()
    {
        await SeedAsync(_userId, _studioId, NotificationType.ManualReminder, NotificationChannel.Email, enabled: true);

        (await ClientReminderEmails.IsOnAsync(_db, _userId, _clientId, _studioId, NotificationType.ManualReminder, default))
            .Should().BeTrue();
    }

    [Fact]
    public async Task IsOnAsync_AutomaticOff_DoesNotTurnManualOff_AndTheOtherWayRound()
    {
        await SeedAsync(_userId, _studioId, NotificationType.AppointmentReminder, NotificationChannel.Email, enabled: false);
        Guid otherUser = Guid.NewGuid();
        await SeedAsync(otherUser, _studioId, NotificationType.ManualReminder, NotificationChannel.Email, enabled: false);

        (await ClientReminderEmails.IsOnAsync(_db, _userId, _clientId, _studioId, NotificationType.ManualReminder, default))
            .Should().BeTrue();
        (await ClientReminderEmails.IsOnAsync(_db, otherUser, Guid.NewGuid(), _studioId, NotificationType.AppointmentReminder, default))
            .Should().BeTrue();
    }

    [Fact]
    public async Task IsOnAsync_TurnedOffAtAnotherStudio_IsOnHere()
    {
        await SeedAsync(_userId, Guid.NewGuid(), NotificationType.AppointmentReminder, NotificationChannel.Email, enabled: false);

        (await ClientReminderEmails.IsOnAsync(_db, _userId, _clientId, _studioId, NotificationType.AppointmentReminder, default))
            .Should().BeTrue();
    }

    [Fact]
    public async Task IsOnAsync_AnotherClientTurnedOff_IsOnForThisClient()
    {
        await SeedAsync(Guid.NewGuid(), _studioId, NotificationType.AppointmentReminder, NotificationChannel.Email, enabled: false);

        (await ClientReminderEmails.IsOnAsync(_db, _userId, _clientId, _studioId, NotificationType.AppointmentReminder, default))
            .Should().BeTrue();
    }

    [Fact]
    public async Task IsOnAsync_OnlyAnSmsRowSaysOff_TheEmailIsStillOn()
    {
        await SeedAsync(_userId, _studioId, NotificationType.AppointmentReminder, NotificationChannel.Sms, enabled: false);

        (await ClientReminderEmails.IsOnAsync(_db, _userId, _clientId, _studioId, NotificationType.AppointmentReminder, default))
            .Should().BeTrue();
    }

    [Theory]
    [InlineData("https://tattooos.co")]
    [InlineData("https://tattooos.co/")]
    public void PageUrl_IsTheEmailPreferencesPage_WithTheTokenInTheFragment(string baseUrl)
    {
        ClientPreferenceLinks.PageUrl(baseUrl, "abc_-.def")
            .Should().Be("https://tattooos.co/email-preferences#t=abc_-.def");
    }

    [Theory]
    [InlineData("https://tattooos.co")]
    [InlineData("https://tattooos.co/")]
    public void OneClickUnsubscribeUrl_IsThePublicApiRoute(string baseUrl)
    {
        ClientPreferenceLinks.OneClickUnsubscribeUrl(baseUrl, "abc_-.def")
            .Should().Be("https://tattooos.co/api/v1/public/unsubscribe/abc_-.def");
    }

    [Fact]
    public void FooterHtml_LinksToThePreferencePage()
    {
        string footer = ClientReminderEmails.FooterHtml("https://staging.example.test/email-preferences#t=tok");

        footer.Should().Contain("href=\"https://staging.example.test/email-preferences#t=tok\"");
        footer.Should().Contain("Change your email preferences");
    }
}
