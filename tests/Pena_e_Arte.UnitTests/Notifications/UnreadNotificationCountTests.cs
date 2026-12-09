using FluentAssertions;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Pena_e_Arte.API.Endpoints;
using Pena_e_Arte.Application.Notifications.Commands;
using Pena_e_Arte.Application.Notifications.Queries;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Notifications;

/// <summary>
/// RT3: the bell's badge is the server's count of the caller's own rows created since they last opened their
/// notifications, not a count of pushes. The count uses the same visibility as GET /notifications.
/// </summary>
public class UnreadNotificationCountTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly SettableClock _clock = new(Start);
    private readonly Guid _studioId = Guid.NewGuid();

    public UnreadNotificationCountTests()
    {
        _tenant.StudioId.Returns(_studioId);
    }

    private async Task<int> CountFor(ICurrentUser user) =>
        (await new GetUnreadNotificationCountHandler(_db, user, _tenant, _clock)
            .Handle(new GetUnreadNotificationCountQuery(), default)).Count;

    private Task MarkSeenFor(ICurrentUser user) =>
        new MarkNotificationsSeenHandler(_db, user, _tenant, _clock)
            .Handle(new MarkNotificationsSeenCommand(), default);

    private NotificationLog AddLog(
        DateTime createdAt,
        NotificationRecipientType recipientType = NotificationRecipientType.Client,
        Guid? recipientId = null,
        Guid? studioId = null)
    {
        NotificationLog log = new()
        {
            StudioId = studioId ?? _studioId,
            RecipientId = recipientId ?? Guid.NewGuid(),
            RecipientType = recipientType,
            Channel = NotificationChannel.InApp,
            Body = "Body",
            SentAt = createdAt,
            IsSuccess = true,
            CreatedAt = createdAt,
        };
        _db.NotificationLogs.Add(log);
        return log;
    }

    private DateTime Ago(TimeSpan span) => Start.UtcDateTime - span;

    // ── The count ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task Owner_WhoNeverOpenedTheBell_CountsTheLastDayOnly()
    {
        AddLog(Ago(TimeSpan.FromHours(2)));
        AddLog(Ago(TimeSpan.FromHours(23)));
        AddLog(Ago(TimeSpan.FromDays(3)));
        await _db.SaveChangesAsync();

        (await CountFor(FakeCurrentUser.Owner())).Should().Be(2);
    }

    [Fact]
    public async Task Owner_CountsOnlyRowsCreatedAfterTheyLastOpenedTheBell()
    {
        FakeCurrentUser owner = FakeCurrentUser.Owner();
        AddLog(Ago(TimeSpan.FromMinutes(30)));
        await _db.SaveChangesAsync();

        await MarkSeenFor(owner);
        (await CountFor(owner)).Should().Be(0);

        _clock.Advance(TimeSpan.FromMinutes(5));
        AddLog(_clock.GetUtcNow().UtcDateTime);
        await _db.SaveChangesAsync();

        (await CountFor(owner)).Should().Be(1);
    }

    [Fact]
    public async Task Artist_CountsOnlyTheirOwnRows()
    {
        FakeCurrentUser artistUser = FakeCurrentUser.Artist();
        Artist artist = new()
        {
            StudioId = _studioId,
            UserId = artistUser.UserId,
            FirstName = "Art",
            LastName = "Ist",
            Email = $"{Guid.NewGuid()}@test.com",
        };
        _db.Artists.Add(artist);
        AddLog(Ago(TimeSpan.FromHours(1)), NotificationRecipientType.Artist, artist.Id);
        AddLog(Ago(TimeSpan.FromHours(1)), NotificationRecipientType.Artist);
        AddLog(Ago(TimeSpan.FromHours(1)), NotificationRecipientType.Client);
        await _db.SaveChangesAsync();

        (await CountFor(artistUser)).Should().Be(1);
    }

    [Fact]
    public async Task Client_CountsOnlyTheirOwnRows()
    {
        FakeCurrentUser clientUser = FakeCurrentUser.Client();
        Client client = new()
        {
            StudioId = _studioId,
            UserId = clientUser.UserId,
            FirstName = "Cli",
            LastName = "Ent",
            Email = $"{Guid.NewGuid()}@test.com",
        };
        _db.Clients.Add(client);
        AddLog(Ago(TimeSpan.FromHours(1)), NotificationRecipientType.Client, client.Id);
        AddLog(Ago(TimeSpan.FromHours(1)), NotificationRecipientType.Client);
        AddLog(Ago(TimeSpan.FromHours(1)), NotificationRecipientType.Studio, _studioId);
        await _db.SaveChangesAsync();

        (await CountFor(clientUser)).Should().Be(1);
    }

    [Fact]
    public async Task Admin_CountsAdminRowsOfEveryStudio()
    {
        Guid otherStudio = Guid.NewGuid();
        AddLog(Ago(TimeSpan.FromHours(1)), NotificationRecipientType.Admin, _studioId);
        AddLog(Ago(TimeSpan.FromHours(1)), NotificationRecipientType.Admin, otherStudio, otherStudio);
        AddLog(Ago(TimeSpan.FromHours(1)), NotificationRecipientType.Client);
        await _db.SaveChangesAsync();

        (await CountFor(FakeCurrentUser.Admin())).Should().Be(2);
    }

    [Fact]
    public async Task AnotherUsersMarker_DoesNotChangeMyCount()
    {
        FakeCurrentUser me = FakeCurrentUser.Owner();
        FakeCurrentUser coOwner = FakeCurrentUser.Owner();
        AddLog(Ago(TimeSpan.FromHours(1)));
        await _db.SaveChangesAsync();

        await MarkSeenFor(coOwner);

        (await CountFor(me)).Should().Be(1);
        (await CountFor(coOwner)).Should().Be(0);
    }

    [Fact]
    public async Task AMarkerAtAnotherStudio_DoesNotApplyHere()
    {
        FakeCurrentUser owner = FakeCurrentUser.Owner();
        Guid otherStudio = Guid.NewGuid();
        _db.NotificationSeenMarkers.Add(NotificationSeenMarker.Create(owner.UserId, otherStudio, Start.UtcDateTime));
        AddLog(Ago(TimeSpan.FromHours(1)));
        await _db.SaveChangesAsync();

        (await CountFor(owner)).Should().Be(1);
    }

    // ── Marking as seen ────────────────────────────────────────────────────────

    [Fact]
    public async Task MarkSeen_FirstTime_CreatesOneMarkerForTheSignedInStudio()
    {
        FakeCurrentUser owner = FakeCurrentUser.Owner();

        await MarkSeenFor(owner);

        NotificationSeenMarker marker = _db.NotificationSeenMarkers.Should().ContainSingle().Subject;
        marker.UserId.Should().Be(owner.UserId);
        marker.StudioId.Should().Be(_studioId);
        marker.SeenAt.Should().Be(Start.UtcDateTime);
    }

    [Fact]
    public async Task MarkSeen_Again_MovesTheSameMarkerForward()
    {
        FakeCurrentUser owner = FakeCurrentUser.Owner();
        await MarkSeenFor(owner);

        _clock.Advance(TimeSpan.FromHours(1));
        await MarkSeenFor(owner);

        NotificationSeenMarker marker = _db.NotificationSeenMarkers.Should().ContainSingle().Subject;
        marker.SeenAt.Should().Be(Start.UtcDateTime.AddHours(1));
    }

    [Fact]
    public async Task MarkSeen_ByAnAdmin_UsesThePlatformMarker()
    {
        FakeCurrentUser admin = FakeCurrentUser.Admin();

        await MarkSeenFor(admin);

        _db.NotificationSeenMarkers.Should().ContainSingle().Which.StudioId.Should().Be(Guid.Empty);
    }

    [Fact]
    public void Marker_NeverMovesBackwards()
    {
        NotificationSeenMarker marker = NotificationSeenMarker.Create(Guid.NewGuid(), Guid.NewGuid(), Start.UtcDateTime);

        marker.MarkSeen(Start.UtcDateTime.AddMinutes(-10));

        marker.SeenAt.Should().Be(Start.UtcDateTime);
    }

    // ── Endpoints ──────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("GET", "/api/v1/notifications/unread-count")]
    [InlineData("POST", "/api/v1/notifications/seen")]
    public void Endpoints_RequireTheClientAndAbovePolicy(string method, string pattern)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Services.AddSingleton(Substitute.For<ISender>());
        builder.Services.AddAuthorization();
        using WebApplication app = builder.Build();
        app.MapNotificationEndpoints();

        RouteEndpoint endpoint = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(ds => ds.Endpoints)
            .OfType<RouteEndpoint>()
            .Single(e =>
                e.RoutePattern.RawText == pattern &&
                (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains(method) ?? false));

        endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
            .Should().Contain(a => a.Policy == "ClientAndAbove");
    }

    private sealed class SettableClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan span) => _now += span;
    }
}
