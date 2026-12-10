using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Infrastructure.Persistence;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>
/// OPT3 (10 Dec 2026): <c>client_notification_preferences.UserId</c> holds an Identity user id for a client with an
/// account and the <c>Client</c> row's id for a client without one (OPT2). How each is generated:
/// <list type="bullet">
/// <item>user id: <c>IdentityUser</c>'s constructor sets <c>Id = Guid.NewGuid().ToString()</c>, and Identity creates
/// every account through it;</item>
/// <item>client id: <c>TenantEntity.Id</c> is <c>init</c> with <c>Guid.NewGuid()</c>, and no client is created with a
/// chosen id outside the dev seed (whose fixed ids use different prefixes: dddd... users, eeee... clients).</item>
/// </list>
/// Both are random v4 Guids (122 random bits) from the same generator, so a collision is as likely as two random
/// Guids being equal. The unique index then keeps (UserId, StudioId) rows unique per type and channel either way.
/// </summary>
[Collection("Database")]
public class ClientNotificationPreferenceOwnerIdTests(DatabaseFixture fixture)
{
    [Fact]
    public void UserIds_And_ClientIds_AreBothRandomVersion4Guids_AndDoNotOverlap()
    {
        const int count = 20_000;
        HashSet<Guid> userIds = [];
        HashSet<Guid> clientIds = [];
        for (int i = 0; i < count; i++)
        {
            userIds.Add(Guid.Parse(new IdentityUser().Id));
            clientIds.Add(new Client().Id);
        }

        userIds.Should().HaveCount(count);
        clientIds.Should().HaveCount(count);
        userIds.Should().OnlyContain(id => id.Version == 4 && (id.Variant & 0xC) == 0x8, "an Identity user id is a random v4 Guid");
        clientIds.Should().OnlyContain(id => id.Version == 4 && (id.Variant & 0xC) == 0x8, "a client id is a random v4 Guid");
        userIds.Overlaps(clientIds).Should().BeFalse();
    }

    [Fact]
    public async Task AnAccountsRow_And_AnAccountlessClientsRow_AtTheSameStudio_AreSeparate_AndEachOwnerIsUniqueThere()
    {
        Guid studioId = Guid.NewGuid();
        Guid userId = Guid.Parse(new IdentityUser().Id);
        Guid clientId = new Client().Id;

        await using (AppDbContext db = fixture.CreateDbContext(Guid.Empty))
        {
            db.ClientNotificationPreferences.Add(Row(userId, studioId, enabled: false));
            db.ClientNotificationPreferences.Add(Row(clientId, studioId, enabled: true));
            await db.SaveChangesAsync();
        }

        await using (AppDbContext verify = fixture.CreateDbContext(Guid.Empty))
        {
            List<ClientNotificationPreference> rows = await verify.ClientNotificationPreferences
                .Where(p => p.StudioId == studioId).ToListAsync();
            rows.Should().HaveCount(2);
            rows.Single(r => r.UserId == userId).IsEnabled.Should().BeFalse();
            rows.Single(r => r.UserId == clientId).IsEnabled.Should().BeTrue();
        }

        // A second row for the same owner, studio, type and channel is refused, for a client id as for a user id.
        foreach (Guid owner in new[] { userId, clientId })
        {
            await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
            db.ClientNotificationPreferences.Add(Row(owner, studioId, enabled: true));
            Func<Task> duplicate = () => db.SaveChangesAsync();
            await duplicate.Should().ThrowAsync<DbUpdateException>();
        }
    }

    private static ClientNotificationPreference Row(Guid owner, Guid studioId, bool enabled) => new()
    {
        UserId = owner,
        StudioId = studioId,
        Type = NotificationType.AppointmentReminder,
        Channel = NotificationChannel.Email,
        IsEnabled = enabled,
        UpdatedAt = new DateTime(2026, 12, 10, 9, 0, 0, DateTimeKind.Utc),
    };
}
