using FluentAssertions;
using NSubstitute;
using Pena_e_Arte.Application.Notifications.Commands;
using Pena_e_Arte.Application.Notifications.Queries;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.IntegrationTests.Infrastructure;

namespace Pena_e_Arte.IntegrationTests.Application;

/// <summary>
/// RT3 on real MySQL: the bell's unread count (the NotificationSeenMarkers table, its unique index on user and
/// studio, the count under the real tenant filter, and the admin's cross-studio branch).
/// </summary>
[Collection("Database")]
public class UnreadNotificationCountIntegrationTests(DatabaseFixture fixture)
{
    [Fact]
    public async Task Owner_CountDropsToZeroWhenSeen_AndANewRowCountsAgain()
    {
        Guid studioId = await SeedStudio();
        ICurrentUser owner = User("owner");
        await AddLog(studioId, NotificationRecipientType.Client, DateTime.UtcNow.AddMinutes(-30));

        (await Count(studioId, owner)).Should().Be(1);

        await MarkSeen(studioId, owner);
        (await Count(studioId, owner)).Should().Be(0);

        await AddLog(studioId, NotificationRecipientType.Client, DateTime.UtcNow.AddMinutes(1));
        (await Count(studioId, owner)).Should().Be(1);
    }

    [Fact]
    public async Task Owner_DoesNotCountAnotherStudiosRows()
    {
        Guid studioId = await SeedStudio();
        Guid otherStudioId = await SeedStudio();
        await AddLog(otherStudioId, NotificationRecipientType.Client, DateTime.UtcNow.AddMinutes(-5));

        (await Count(studioId, User("owner"))).Should().Be(0);
    }

    [Fact]
    public async Task Admin_CountsAdminRowsOfEveryStudio_ThroughTheExistingCrossStudioBranch()
    {
        Guid studioA = await SeedStudio();
        Guid studioB = await SeedStudio();
        await AddLog(studioA, NotificationRecipientType.Admin, DateTime.UtcNow.AddMinutes(-5), recipientId: studioA);
        await AddLog(studioB, NotificationRecipientType.Admin, DateTime.UtcNow.AddMinutes(-5), recipientId: studioB);
        ICurrentUser admin = User("admin");

        // Other tests in the collection add admin rows too, so compare before and after marking seen.
        (await Count(Guid.Empty, admin)).Should().BeGreaterThanOrEqualTo(2);
        await MarkSeen(Guid.Empty, admin);
        (await Count(Guid.Empty, admin)).Should().Be(0);
    }

    [Fact]
    public async Task MarkSeen_FromTwoTabsAtOnce_LeavesOneMarker_AndNeitherFails()
    {
        Guid studioId = await SeedStudio();
        ICurrentUser owner = User("owner");

        await Task.WhenAll(MarkSeen(studioId, owner), MarkSeen(studioId, owner));
        await MarkSeen(studioId, owner);

        await using AppDbContext db = fixture.CreateDbContext(studioId);
        db.NotificationSeenMarkers.Count(m => m.UserId == owner.UserId).Should().Be(1);
    }

    private static ICurrentUser User(string role)
    {
        ICurrentUser user = Substitute.For<ICurrentUser>();
        user.UserId.Returns(Guid.NewGuid());
        user.Role.Returns(role);
        return user;
    }

    private static CurrentTenantService Tenant(Guid studioId)
    {
        CurrentTenantService tenant = new();
        if (studioId != Guid.Empty) tenant.SetTenant(studioId);
        return tenant;
    }

    private async Task<int> Count(Guid studioId, ICurrentUser user)
    {
        await using AppDbContext db = fixture.CreateDbContext(studioId);
        return (await new GetUnreadNotificationCountHandler(db, user, Tenant(studioId), TimeProvider.System)
            .Handle(new GetUnreadNotificationCountQuery(), default)).Count;
    }

    private async Task MarkSeen(Guid studioId, ICurrentUser user)
    {
        await using AppDbContext db = fixture.CreateDbContext(studioId);
        await new MarkNotificationsSeenHandler(db, user, Tenant(studioId), TimeProvider.System)
            .Handle(new MarkNotificationsSeenCommand(), default);
    }

    private async Task<Guid> SeedStudio()
    {
        Guid studioId = Guid.NewGuid();
        await using AppDbContext db = fixture.CreateDbContext(studioId);
        db.Studios.Add(new Studio
        {
            Id = studioId,
            Name = "Bell",
            Slug = studioId.ToString("N")[..8],
            CountryCode = "AL",
            Currency = "EUR",
        });
        await db.SaveChangesAsync();
        return studioId;
    }

    private async Task AddLog(
        Guid studioId, NotificationRecipientType recipientType, DateTime createdAt, Guid? recipientId = null)
    {
        await using AppDbContext db = fixture.CreateDbContext(studioId);
        db.NotificationLogs.Add(new NotificationLog
        {
            StudioId = studioId,
            RecipientId = recipientId ?? Guid.NewGuid(),
            RecipientType = recipientType,
            Channel = NotificationChannel.InApp,
            Body = "Body",
            SentAt = createdAt,
            IsSuccess = true,
            CreatedAt = createdAt,
        });
        await db.SaveChangesAsync();
    }
}
