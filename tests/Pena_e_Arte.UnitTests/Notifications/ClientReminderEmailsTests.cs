using System.Web;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Pena_e_Arte.Application.Notifications;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Infrastructure.Services.Marketing;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Notifications;

public class ClientReminderEmailsTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _clientId = Guid.NewGuid();
    private readonly Guid _studioId = Guid.NewGuid();

    private async Task SeedAsync(
        Guid userId, Guid studioId, NotificationType type, NotificationChannel channel, bool enabled,
        DateTime updatedAt = default)
    {
        _db.ClientNotificationPreferences.Add(new ClientNotificationPreference
        {
            UserId = userId,
            StudioId = studioId,
            Type = type,
            Channel = channel,
            IsEnabled = enabled,
            UpdatedAt = updatedAt,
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

    // OPT3: the latest change wins between the account's row and the row the link stored under the client id.
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task IsOnAsync_RowsUnderBothIds_TheOneChangedLastWins(bool accountOn, bool linkOn)
    {
        DateTime earlier = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);
        DateTime later = earlier.AddMinutes(1);
        await SeedAsync(_userId, _studioId, NotificationType.AppointmentReminder, NotificationChannel.Email, accountOn, earlier);
        await SeedAsync(_clientId, _studioId, NotificationType.AppointmentReminder, NotificationChannel.Email, linkOn, later);

        (await ClientReminderEmails.IsOnAsync(_db, _userId, _clientId, _studioId, NotificationType.AppointmentReminder, default))
            .Should().Be(linkOn, "the link's row was changed after the account's");

        // The client then changes it while signed in: that is now the latest.
        await SeedAsync(_userId, _studioId, NotificationType.ManualReminder, NotificationChannel.Email, accountOn, later.AddMinutes(1));
        await SeedAsync(_clientId, _studioId, NotificationType.ManualReminder, NotificationChannel.Email, linkOn, later);
        (await ClientReminderEmails.IsOnAsync(_db, _userId, _clientId, _studioId, NotificationType.ManualReminder, default))
            .Should().Be(accountOn, "the account's row was changed after the link's");
    }

    [Fact]
    public async Task IsOnAsync_RowsUnderBothIds_SameTime_TheAccountsRowWins()
    {
        // Rows from before OPT3 all carry the migration's default time: the rule before OPT3 (account wins) holds.
        await SeedAsync(_userId, _studioId, NotificationType.AppointmentReminder, NotificationChannel.Email, enabled: true);
        await SeedAsync(_clientId, _studioId, NotificationType.AppointmentReminder, NotificationChannel.Email, enabled: false);

        (await ClientReminderEmails.IsOnAsync(_db, _userId, _clientId, _studioId, NotificationType.AppointmentReminder, default))
            .Should().BeTrue();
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

    [Theory]
    [InlineData("https://staging.example.test")]
    [InlineData("https://staging.example.test/")]
    public void UnsubscribePageUrl_IsOnTheGivenBaseUrl(string baseUrl)
    {
        ClientPreferenceLinks.UnsubscribePageUrl(baseUrl, "abc.def")
            .Should().Be("https://staging.example.test/unsubscribe?token=abc.def");
    }

    // OPT3: the opt-out token is standard Base64. Unescaped, a "+" reads back as a space (as UnsubscribePage's
    // URLSearchParams does) and the link was refused as invalid.
    [Fact]
    public void UnsubscribePageUrl_ARealTokenWithPlusSlashOrEquals_ReadsBackExactly_AndStillVerifies()
    {
        MarketingOptOutSigner signer = new(Options.Create(new MarketingOptOutOptions
        {
            StateSigningKey = Convert.ToBase64String(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray()),
        }));
        Guid clientId;
        string token;
        do
        {
            clientId = Guid.NewGuid();
            token = signer.Sign(clientId);
        } while (!token.Contains('+'));

        string url = ClientPreferenceLinks.UnsubscribePageUrl("https://app.example.test", token);
        string? readBack = HttpUtility.ParseQueryString(new Uri(url).Query)["token"];

        readBack.Should().Be(token);
        signer.TryValidate(readBack!, out Guid verified).Should().BeTrue();
        verified.Should().Be(clientId);

        // What the hard-coded link did before OPT3: the "+" comes back as a space and the token no longer verifies.
        string? unescaped = HttpUtility.ParseQueryString($"?token={token}")["token"];
        signer.TryValidate(unescaped!, out _).Should().BeFalse();
    }

    [Fact]
    public void FooterHtml_LinksToThePreferencePage()
    {
        string footer = ClientReminderEmails.FooterHtml("https://staging.example.test/email-preferences#t=tok");

        footer.Should().Contain("href=\"https://staging.example.test/email-preferences#t=tok\"");
        footer.Should().Contain("Change your email preferences");
    }
}
