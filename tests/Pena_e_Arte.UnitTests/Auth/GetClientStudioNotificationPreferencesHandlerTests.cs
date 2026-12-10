using FluentAssertions;
using NSubstitute;
using Pena_e_Arte.Application.Auth.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Auth;

public class GetClientStudioNotificationPreferencesHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();
    private readonly FakeCurrentUser _currentUser = FakeCurrentUser.Client();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();

    private GetClientStudioNotificationPreferencesHandler CreateSut() => new(_db, _identity, _currentUser, _tenant);

    private Client SeedClientRow(Guid studioId, bool marketingOptIn)
    {
        Client client = new() { StudioId = studioId, UserId = _currentUser.UserId, Email = "c@example.test", MarketingOptIn = marketingOptIn };
        _db.Clients.Add(client);
        _db.SaveChanges();
        return client;
    }

    private void SeedRow(Guid owner, Guid studioId, NotificationType type, bool enabled, DateTime updatedAt)
    {
        _db.ClientNotificationPreferences.Add(new ClientNotificationPreference
        {
            UserId = owner,
            StudioId = studioId,
            Type = type,
            Channel = NotificationChannel.Email,
            IsEnabled = enabled,
            UpdatedAt = updatedAt,
        });
        _db.SaveChanges();
    }

    // ── OPT3: the sheet shows what the link shows ──

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Handle_CampaignSwitch_IsTheClientRowsMarketingOptIn(bool optIn)
    {
        Guid studioId = Guid.NewGuid();
        UserHasTenantIds(studioId);
        SeedClientRow(studioId, optIn);

        ClientNotificationPreferencesResponse result = await CreateSut().Handle(
            new GetClientStudioNotificationPreferencesQuery(studioId), default);

        result.CampaignEmails.Should().Be(optIn);
        _tenant.Received().SetTenant(studioId);
    }

    [Fact]
    public async Task Handle_NoClientRowAtTheStudio_CampaignSwitchIsNull()
    {
        Guid studioId = Guid.NewGuid();
        UserHasTenantIds(studioId);

        ClientNotificationPreferencesResponse result = await CreateSut().Handle(
            new GetClientStudioNotificationPreferencesQuery(studioId), default);

        result.CampaignEmails.Should().BeNull();
    }

    [Fact]
    public async Task Handle_AReminderTurnedOffByLink_BeforeTheClientHadAnAccount_ShowsOff()
    {
        Guid studioId = Guid.NewGuid();
        UserHasTenantIds(studioId);
        Client client = SeedClientRow(studioId, marketingOptIn: true);
        SeedRow(client.Id, studioId, NotificationType.AppointmentReminder, enabled: false, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));

        ClientNotificationPreferencesResponse result = await CreateSut().Handle(
            new GetClientStudioNotificationPreferencesQuery(studioId), default);

        result.Preferences.Single(p => p.Type == nameof(NotificationType.AppointmentReminder)).IsEnabled.Should().BeFalse();
        result.Preferences.Single(p => p.Type == nameof(NotificationType.ManualReminder)).IsEnabled.Should().BeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Handle_RowsUnderBothIds_TheLatestChangeWins(bool linkIsLater)
    {
        Guid studioId = Guid.NewGuid();
        UserHasTenantIds(studioId);
        Client client = SeedClientRow(studioId, marketingOptIn: true);
        DateTime earlier = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        DateTime later = earlier.AddHours(1);
        SeedRow(_currentUser.UserId, studioId, NotificationType.AppointmentReminder, enabled: true, linkIsLater ? earlier : later);
        SeedRow(client.Id, studioId, NotificationType.AppointmentReminder, enabled: false, linkIsLater ? later : earlier);

        ClientNotificationPreferencesResponse result = await CreateSut().Handle(
            new GetClientStudioNotificationPreferencesQuery(studioId), default);

        result.Preferences.Single(p => p.Type == nameof(NotificationType.AppointmentReminder))
            .IsEnabled.Should().Be(!linkIsLater);
    }

    private void UserHasTenantIds(params Guid[] studioIds) =>
        _identity.GetTenantIdsAsync(_currentUser.UserId, Arg.Any<CancellationToken>())
            .Returns((IReadOnlyList<Guid>)studioIds);

    [Fact]
    public async Task Handle_UserNotMemberOfStudio_ThrowsNotFound()
    {
        Guid studioId = Guid.NewGuid();
        UserHasTenantIds(Guid.NewGuid()); // member of a different studio only

        Func<Task> act = () => CreateSut().Handle(
            new GetClientStudioNotificationPreferencesQuery(studioId), default);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Handle_NoSavedPreferences_ReturnsAllTypesDefaultingToEnabled()
    {
        Guid studioId = Guid.NewGuid();
        UserHasTenantIds(studioId);

        ClientNotificationPreferencesResponse result = await CreateSut().Handle(
            new GetClientStudioNotificationPreferencesQuery(studioId), default);

        result.Preferences.Should().HaveCount(12); // 5 client-facing types x 2 channels + 2 reminder emails (Email only)
        result.Preferences.Should().OnlyContain(p => p.IsEnabled);
    }

    [Fact]
    public async Task Handle_OnlyReturnsClientFacingTypes_ExcludesOwnerFacingTypes()
    {
        Guid studioId = Guid.NewGuid();
        UserHasTenantIds(studioId);

        ClientNotificationPreferencesResponse result = await CreateSut().Handle(
            new GetClientStudioNotificationPreferencesQuery(studioId), default);

        result.Preferences.Select(p => p.Type).Distinct().Should().BeEquivalentTo(
        [
            nameof(NotificationType.AppointmentCreated),
            nameof(NotificationType.AppointmentConfirmed),
            nameof(NotificationType.AppointmentCancelled),
            nameof(NotificationType.DepositCaptured),
            nameof(NotificationType.PaymentRefunded),
            nameof(NotificationType.AppointmentReminder),
            nameof(NotificationType.ManualReminder),
        ]);
    }

    [Fact]
    public async Task Handle_ReminderEmailTypes_AreEmailOnly_AndDefaultToOn()
    {
        Guid studioId = Guid.NewGuid();
        UserHasTenantIds(studioId);

        ClientNotificationPreferencesResponse result = await CreateSut().Handle(
            new GetClientStudioNotificationPreferencesQuery(studioId), default);

        foreach (string type in new[] { nameof(NotificationType.AppointmentReminder), nameof(NotificationType.ManualReminder) })
        {
            List<NotificationPreferenceItem> items = result.Preferences.Where(p => p.Type == type).ToList();
            items.Should().ContainSingle();
            items[0].Channel.Should().Be(nameof(NotificationChannel.Email));
            items[0].IsEnabled.Should().BeTrue();
        }
    }

    [Fact]
    public async Task Handle_ReminderEmailTurnedOff_ReflectsSavedValue_OtherReminderStaysOn()
    {
        Guid studioId = Guid.NewGuid();
        UserHasTenantIds(studioId);
        _db.ClientNotificationPreferences.Add(new ClientNotificationPreference
        {
            UserId = _currentUser.UserId,
            StudioId = studioId,
            Type = NotificationType.AppointmentReminder,
            Channel = NotificationChannel.Email,
            IsEnabled = false,
        });
        await _db.SaveChangesAsync();

        ClientNotificationPreferencesResponse result = await CreateSut().Handle(
            new GetClientStudioNotificationPreferencesQuery(studioId), default);

        result.Preferences.Single(p => p.Type == nameof(NotificationType.AppointmentReminder)).IsEnabled.Should().BeFalse();
        result.Preferences.Single(p => p.Type == nameof(NotificationType.ManualReminder)).IsEnabled.Should().BeTrue();
    }

    [Fact]
    public async Task Handle_SavedPreferenceDisabled_ReflectsSavedValue()
    {
        Guid studioId = Guid.NewGuid();
        UserHasTenantIds(studioId);
        _db.ClientNotificationPreferences.Add(new ClientNotificationPreference
        {
            UserId = _currentUser.UserId,
            StudioId = studioId,
            Type = NotificationType.AppointmentCreated,
            Channel = NotificationChannel.Sms,
            IsEnabled = false,
        });
        await _db.SaveChangesAsync();

        ClientNotificationPreferencesResponse result = await CreateSut().Handle(
            new GetClientStudioNotificationPreferencesQuery(studioId), default);

        result.Preferences
            .Single(p => p.Type == nameof(NotificationType.AppointmentCreated) && p.Channel == nameof(NotificationChannel.Sms))
            .IsEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task Handle_PreferenceSavedForDifferentStudio_DoesNotAffectResult()
    {
        Guid studioId = Guid.NewGuid();
        Guid otherStudioId = Guid.NewGuid();
        UserHasTenantIds(studioId, otherStudioId);
        _db.ClientNotificationPreferences.Add(new ClientNotificationPreference
        {
            UserId = _currentUser.UserId,
            StudioId = otherStudioId,
            Type = NotificationType.AppointmentCreated,
            Channel = NotificationChannel.Email,
            IsEnabled = false,
        });
        await _db.SaveChangesAsync();

        ClientNotificationPreferencesResponse result = await CreateSut().Handle(
            new GetClientStudioNotificationPreferencesQuery(studioId), default);

        result.Preferences
            .Single(p => p.Type == nameof(NotificationType.AppointmentCreated) && p.Channel == nameof(NotificationChannel.Email))
            .IsEnabled.Should().BeTrue();
    }
}
