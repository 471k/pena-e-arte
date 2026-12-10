using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Auth.Commands;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Auth;

public class UpdateClientStudioNotificationPreferencesHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();
    private readonly FakeCurrentUser _currentUser = FakeCurrentUser.Client();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);

    private UpdateClientStudioNotificationPreferencesHandler CreateSut() =>
        new(_db, _identity, _currentUser, _tenant, new FixedTimeProvider(Now),
            NullLogger<UpdateClientStudioNotificationPreferencesHandler>.Instance);

    private Client SeedClientRow(Guid studioId, bool marketingOptIn)
    {
        Client client = new() { StudioId = studioId, UserId = _currentUser.UserId, Email = "c@example.test", MarketingOptIn = marketingOptIn };
        _db.Clients.Add(client);
        _db.SaveChanges();
        return client;
    }

    private static List<NotificationPreferenceItem> ReminderItems(bool on) =>
    [
        new(nameof(NotificationType.AppointmentReminder), nameof(NotificationChannel.Email), on),
        new(nameof(NotificationType.ManualReminder), nameof(NotificationChannel.Email), on),
    ];

    // ── OPT3 ──

    [Fact]
    public async Task Handle_EveryRowWritten_IsStampedWithNow_SoItWinsAgainstAnOlderLinkRow()
    {
        Guid studioId = Guid.NewGuid();
        UserHasTenantIds(studioId);
        _db.ClientNotificationPreferences.Add(new ClientNotificationPreference
        {
            UserId = _currentUser.UserId,
            StudioId = studioId,
            Type = NotificationType.AppointmentReminder,
            Channel = NotificationChannel.Email,
            IsEnabled = true,
            UpdatedAt = Now.UtcDateTime.AddDays(-3),
        });
        await _db.SaveChangesAsync();

        await CreateSut().Handle(new UpdateClientStudioNotificationPreferencesCommand(studioId, ReminderItems(false)), default);

        _db.ClientNotificationPreferences.Should().HaveCount(2)
            .And.OnlyContain(p => p.UpdatedAt == Now.UtcDateTime && !p.IsEnabled);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Handle_CampaignSwitch_SetsMarketingOptIn_OnTheCallersClientRowAtThatStudio(bool before, bool after)
    {
        Guid studioId = Guid.NewGuid();
        UserHasTenantIds(studioId);
        Client client = SeedClientRow(studioId, before);

        await CreateSut().Handle(
            new UpdateClientStudioNotificationPreferencesCommand(studioId, ReminderItems(true), CampaignEmails: after), default);

        client.MarketingOptIn.Should().Be(after);
        client.UpdatedAt.Should().Be(Now.UtcDateTime);
        _tenant.Received().SetTenant(studioId);
    }

    [Fact]
    public async Task Handle_NoCampaignSwitchSent_OlderTab_LeavesMarketingOptInAlone()
    {
        Guid studioId = Guid.NewGuid();
        UserHasTenantIds(studioId);
        Client client = SeedClientRow(studioId, marketingOptIn: true);

        await CreateSut().Handle(new UpdateClientStudioNotificationPreferencesCommand(studioId, ReminderItems(false)), default);

        client.MarketingOptIn.Should().BeTrue();
    }

    [Fact]
    public async Task Handle_CampaignSwitch_NeverTouchesAnotherStudiosOrAnotherUsersClientRow()
    {
        Guid studioId = Guid.NewGuid();
        Guid otherStudioId = Guid.NewGuid();
        UserHasTenantIds(studioId, otherStudioId);
        Client mine = SeedClientRow(studioId, marketingOptIn: true);
        Client mineElsewhere = SeedClientRow(otherStudioId, marketingOptIn: true);
        Client someoneElse = new() { StudioId = studioId, UserId = Guid.NewGuid(), Email = "x@example.test", MarketingOptIn = true };
        _db.Clients.Add(someoneElse);
        await _db.SaveChangesAsync();

        await CreateSut().Handle(
            new UpdateClientStudioNotificationPreferencesCommand(studioId, ReminderItems(true), CampaignEmails: false), default);

        mine.MarketingOptIn.Should().BeFalse();
        mineElsewhere.MarketingOptIn.Should().BeTrue();
        someoneElse.MarketingOptIn.Should().BeTrue();
    }

    [Fact]
    public async Task Handle_CampaignSwitch_NotAMemberOfTheStudio_IsNotFound_AndChangesNothing()
    {
        Guid studioId = Guid.NewGuid();
        UserHasTenantIds(Guid.NewGuid());
        Client client = SeedClientRow(studioId, marketingOptIn: true);

        Func<Task> act = () => CreateSut().Handle(
            new UpdateClientStudioNotificationPreferencesCommand(studioId, ReminderItems(true), CampaignEmails: false), default);

        await act.Should().ThrowAsync<NotFoundException>();
        client.MarketingOptIn.Should().BeTrue();
    }

    private void UserHasTenantIds(params Guid[] studioIds) =>
        _identity.GetTenantIdsAsync(_currentUser.UserId, Arg.Any<CancellationToken>())
            .Returns((IReadOnlyList<Guid>)studioIds);

    [Fact]
    public async Task Handle_UserNotMemberOfStudio_ThrowsNotFound()
    {
        Guid studioId = Guid.NewGuid();
        UserHasTenantIds(Guid.NewGuid()); // member of a different studio only
        List<NotificationPreferenceItem> preferences =
        [
            new(nameof(NotificationType.AppointmentCreated), nameof(NotificationChannel.Email), false),
        ];

        Func<Task> act = () => CreateSut().Handle(
            new UpdateClientStudioNotificationPreferencesCommand(studioId, preferences), default);

        await act.Should().ThrowAsync<NotFoundException>();
        _db.ClientNotificationPreferences.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_NewPreference_CreatesRow()
    {
        Guid studioId = Guid.NewGuid();
        UserHasTenantIds(studioId);
        List<NotificationPreferenceItem> preferences =
        [
            new(nameof(NotificationType.AppointmentCreated), nameof(NotificationChannel.Email), false),
        ];

        await CreateSut().Handle(
            new UpdateClientStudioNotificationPreferencesCommand(studioId, preferences), default);

        ClientNotificationPreference created = _db.ClientNotificationPreferences.Single();
        created.UserId.Should().Be(_currentUser.UserId);
        created.StudioId.Should().Be(studioId);
        created.Type.Should().Be(NotificationType.AppointmentCreated);
        created.Channel.Should().Be(NotificationChannel.Email);
        created.IsEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task Handle_ExistingPreference_UpdatesIsEnabled()
    {
        Guid studioId = Guid.NewGuid();
        UserHasTenantIds(studioId);
        _db.ClientNotificationPreferences.Add(new ClientNotificationPreference
        {
            UserId = _currentUser.UserId,
            StudioId = studioId,
            Type = NotificationType.DepositCaptured,
            Channel = NotificationChannel.Sms,
            IsEnabled = true,
        });
        await _db.SaveChangesAsync();

        List<NotificationPreferenceItem> preferences =
        [
            new(nameof(NotificationType.DepositCaptured), nameof(NotificationChannel.Sms), false),
        ];

        await CreateSut().Handle(
            new UpdateClientStudioNotificationPreferencesCommand(studioId, preferences), default);

        _db.ClientNotificationPreferences.Should().ContainSingle().Which.IsEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task Handle_TypeOutsideClientFacingSet_IsIgnored()
    {
        Guid studioId = Guid.NewGuid();
        UserHasTenantIds(studioId);
        List<NotificationPreferenceItem> preferences =
        [
            new(nameof(NotificationType.IntakeFormSubmitted), nameof(NotificationChannel.Email), false),
        ];

        await CreateSut().Handle(
            new UpdateClientStudioNotificationPreferencesCommand(studioId, preferences), default);

        _db.ClientNotificationPreferences.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_PreferenceForOneStudio_DoesNotAffectAnotherStudio()
    {
        Guid studioA = Guid.NewGuid();
        Guid studioB = Guid.NewGuid();
        UserHasTenantIds(studioA, studioB);
        _db.ClientNotificationPreferences.Add(new ClientNotificationPreference
        {
            UserId = _currentUser.UserId,
            StudioId = studioB,
            Type = NotificationType.AppointmentCreated,
            Channel = NotificationChannel.Email,
            IsEnabled = true,
        });
        await _db.SaveChangesAsync();

        List<NotificationPreferenceItem> preferences =
        [
            new(nameof(NotificationType.AppointmentCreated), nameof(NotificationChannel.Email), false),
        ];

        await CreateSut().Handle(
            new UpdateClientStudioNotificationPreferencesCommand(studioA, preferences), default);

        _db.ClientNotificationPreferences.Single(p => p.StudioId == studioB).IsEnabled.Should().BeTrue();
        _db.ClientNotificationPreferences.Single(p => p.StudioId == studioA).IsEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task Handle_ReminderEmailTypes_SavedByEmail()
    {
        Guid studioId = Guid.NewGuid();
        UserHasTenantIds(studioId);
        List<NotificationPreferenceItem> preferences =
        [
            new(nameof(NotificationType.AppointmentReminder), nameof(NotificationChannel.Email), false),
            new(nameof(NotificationType.ManualReminder), nameof(NotificationChannel.Email), true),
        ];

        await CreateSut().Handle(
            new UpdateClientStudioNotificationPreferencesCommand(studioId, preferences), default);

        _db.ClientNotificationPreferences.Should().HaveCount(2);
        _db.ClientNotificationPreferences.Single(p => p.Type == NotificationType.AppointmentReminder)
            .IsEnabled.Should().BeFalse();
        _db.ClientNotificationPreferences.Single(p => p.Type == NotificationType.ManualReminder)
            .IsEnabled.Should().BeTrue();
    }

    [Fact]
    public async Task Handle_ReminderTypeBySms_IsIgnored_TheReminderSmsIsNotAPreference()
    {
        Guid studioId = Guid.NewGuid();
        UserHasTenantIds(studioId);
        List<NotificationPreferenceItem> preferences =
        [
            new(nameof(NotificationType.AppointmentReminder), nameof(NotificationChannel.Sms), false),
            new(nameof(NotificationType.ManualReminder), nameof(NotificationChannel.Sms), false),
        ];

        await CreateSut().Handle(
            new UpdateClientStudioNotificationPreferencesCommand(studioId, preferences), default);

        _db.ClientNotificationPreferences.Should().BeEmpty();
    }
}
