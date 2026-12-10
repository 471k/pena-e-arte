using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.SignalR;
using NSubstitute;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Infrastructure.Hubs;
using Pena_e_Arte.Infrastructure.Services;

namespace Pena_e_Arte.UnitTests.Infrastructure.Services;

/// <summary>
/// A studio event goes to three audiences: the owner (and admins) get every payload; the studio's
/// artists get the payload of the events their screens use and never a notification row; the studio's
/// clients get the event name and nothing about anyone. These tests read what each group was actually sent.
/// </summary>
public class RealtimeNotifierTests
{
    private sealed class HubSpy<THub> where THub : Hub
    {
        public IHubContext<THub> Context { get; } = Substitute.For<IHubContext<THub>>();
        public Dictionary<string, List<(string Method, object?[] Args)>> Sent { get; } = [];

        public HubSpy()
        {
            IHubClients clients = Substitute.For<IHubClients>();
            Context.Clients.Returns(clients);
            clients.Group(Arg.Any<string>()).Returns(call =>
            {
                string group = call.Arg<string>();
                IClientProxy proxy = Substitute.For<IClientProxy>();
                proxy.SendCoreAsync(Arg.Any<string>(), Arg.Any<object?[]>(), Arg.Any<CancellationToken>())
                    .Returns(send =>
                    {
                        if (!Sent.TryGetValue(group, out List<(string, object?[])>? list)) Sent[group] = list = [];
                        list.Add((send.ArgAt<string>(0), send.ArgAt<object?[]>(1)));
                        return Task.CompletedTask;
                    });
                return proxy;
            });
        }
    }

    private sealed record Sut(
        RealtimeNotifier Notifier,
        HubSpy<ScheduleHub> Schedule,
        HubSpy<DesignHub> Design,
        HubSpy<NotificationHub> Notification);

    private static Sut Build()
    {
        HubSpy<ScheduleHub> schedule = new();
        HubSpy<DesignHub> design = new();
        HubSpy<NotificationHub> notification = new();
        RealtimeNotifier notifier = new(
            schedule.Context, design.Context, notification.Context,
            Substitute.For<IHubContext<SupportHub>>(), Substitute.For<IHubContext<ChatHub>>());
        return new Sut(notifier, schedule, design, notification);
    }

    private static NotificationLogResponse Row(Guid id, DateTime sentAt) => new(
        id, Guid.NewGuid(), "Arta Client", "InApp", "Reminder", "Arta, your session is tomorrow at 14:00.",
        sentAt, true, sentAt);

    /// <summary>Asserts that a group was sent exactly <c>{ id, sentAt }</c> and no text of the row.</summary>
    private static void ShouldBeTheSignalOnly(object? sent, Guid rowId, DateTime sentAt)
    {
        sent.Should().BeOfType<RealtimeNotifier.NotificationSignal>();

        // As SignalR's JSON protocol writes it (camelCase): exactly two properties, and no text of the row.
        string json = JsonSerializer.Serialize(sent, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using JsonDocument doc = JsonDocument.Parse(json);
        doc.RootElement.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(["id", "sentAt"]);
        doc.RootElement.GetProperty("id").GetGuid().Should().Be(rowId);
        doc.RootElement.GetProperty("sentAt").GetDateTime().Should().Be(sentAt);
        json.Should().NotContain("Arta").And.NotContain("session").And.NotContain("Reminder");
    }

    [Fact]
    public async Task AScheduleEvent_GivesOwnersAndArtistsThePayload_AndClientsTheNameOnly()
    {
        Guid studioId = Guid.NewGuid();
        Sut sut = Build();
        object payload = new { ClientName = "Arta Client", Price = 120m };

        await sut.Notifier.NotifyStudioAsync(studioId, "AppointmentCreated", payload, CancellationToken.None);

        (string method, object?[] args) = sut.Schedule.Sent[$"studio:{studioId}"].Should().ContainSingle().Subject;
        method.Should().Be("AppointmentCreated");
        args.Should().ContainSingle().Which.Should().BeSameAs(payload);

        (string artistMethod, object?[] artistArgs) =
            sut.Schedule.Sent[$"studio-artists:{studioId}"].Should().ContainSingle().Subject;
        artistMethod.Should().Be("AppointmentCreated");
        artistArgs.Should().ContainSingle().Which.Should().BeSameAs(payload);

        (string clientMethod, object?[] clientArgs) =
            sut.Schedule.Sent[$"studio-clients:{studioId}"].Should().ContainSingle().Subject;
        clientMethod.Should().Be("AppointmentCreated");
        clientArgs.Should().BeEmpty("a client is told that something changed, never what or whose");

        sut.Design.Sent.Should().BeEmpty();
        sut.Notification.Sent.Should().BeEmpty();
    }

    [Theory]
    [InlineData("DesignUploaded")]
    [InlineData("DesignReviewed")]
    [InlineData("DesignRevisionExpired")]
    public async Task ADesignEvent_GoesThroughTheDesignHub_ToAllThreeAudiences(string eventName)
    {
        Guid studioId = Guid.NewGuid();
        Sut sut = Build();
        object payload = new { designId = Guid.NewGuid() };

        await sut.Notifier.NotifyStudioAsync(studioId, eventName, payload, CancellationToken.None);

        sut.Design.Sent[$"studio:{studioId}"].Should().ContainSingle().Which.Args.Should().ContainSingle()
            .Which.Should().BeSameAs(payload);
        sut.Design.Sent[$"studio-artists:{studioId}"].Should().ContainSingle().Which.Args.Should().ContainSingle()
            .Which.Should().BeSameAs(payload);
        sut.Design.Sent[$"studio-clients:{studioId}"].Should().ContainSingle().Which.Args.Should().BeEmpty();
        sut.Schedule.Sent.Should().BeEmpty();
    }

    /// <summary>
    /// The events the artist screens listen for (frontend useSignalR): artists keep the full payload,
    /// exactly as before the 8 December 2026 split. This list is the one in the notifier; an event
    /// dropped from it by mistake fails here.
    /// </summary>
    [Theory]
    [InlineData("AppointmentCreated")]
    [InlineData("AppointmentConfirmed")]
    [InlineData("AppointmentCompleted")]
    [InlineData("AppointmentNoShow")]
    [InlineData("AppointmentCancelled")]
    [InlineData("DepositCaptured")]
    [InlineData("PaymentAuthorized")]
    [InlineData("PaymentRefunded")]
    [InlineData("DesignUploaded")]
    [InlineData("DesignReviewed")]
    [InlineData("DesignRevisionExpired")]
    public async Task AnEventTheArtistScreensUse_GivesArtistsTheFullPayload(string eventName)
    {
        Guid studioId = Guid.NewGuid();
        Sut sut = Build();
        object payload = new { appointmentId = Guid.NewGuid() };

        await sut.Notifier.NotifyStudioAsync(studioId, eventName, payload, CancellationToken.None);

        List<(string Method, object?[] Args)> toArtists = sut.Schedule.Sent
            .Concat(sut.Design.Sent)
            .Where(g => g.Key == $"studio-artists:{studioId}")
            .SelectMany(g => g.Value)
            .ToList();
        (string method, object?[] args) = toArtists.Should().ContainSingle().Subject;
        method.Should().Be(eventName);
        args.Should().ContainSingle().Which.Should().BeSameAs(payload);
    }

    /// <summary>
    /// Events the artist screens hear by name only (RT3 added handlers for the first three that read no
    /// payload), and any event added later: the artists' group gets the name only until the event is put
    /// on the notifier's list on purpose. Owners still get the payload.
    /// </summary>
    [Theory]
    [InlineData("AppointmentUpdated")]
    [InlineData("AppointmentArtistAssigned")]
    [InlineData("PaymentIntentCreated")]
    [InlineData("AnEventAddedNextYear")]
    public async Task AnyOtherEvent_GivesArtistsTheNameOnly_AndOwnersThePayload(string eventName)
    {
        Guid studioId = Guid.NewGuid();
        Sut sut = Build();
        object payload = new { ClientName = "Arta Client", Amount = 50m };

        await sut.Notifier.NotifyStudioAsync(studioId, eventName, payload, CancellationToken.None);

        sut.Schedule.Sent[$"studio:{studioId}"].Should().ContainSingle().Which.Args.Should().ContainSingle()
            .Which.Should().BeSameAs(payload);

        (string method, object?[] args) = sut.Schedule.Sent[$"studio-artists:{studioId}"].Should().ContainSingle().Subject;
        method.Should().Be(eventName);
        args.Should().BeEmpty();

        sut.Schedule.Sent[$"studio-clients:{studioId}"].Should().ContainSingle().Which.Args.Should().BeEmpty();
    }

    /// <summary>
    /// The row a reminder job pushes carries the client's name and the message text. The owner gets it.
    /// The artists' and the clients' groups get the row's id and time only, which is what the app needs
    /// to ask the API whether the row is in this person's own list (GET /notifications shows an artist
    /// only the rows addressed to them).
    /// </summary>
    [Fact]
    public async Task ANotification_GivesOwnersTheRow_AndArtistsAndClientsOnlyItsIdAndTime()
    {
        Guid studioId = Guid.NewGuid();
        Guid rowId = Guid.NewGuid();
        DateTime sentAt = new(2026, 12, 7, 18, 30, 0, DateTimeKind.Utc);
        NotificationLogResponse row = Row(rowId, sentAt);
        Sut sut = Build();

        await sut.Notifier.NotifyStudioAsync(studioId, "NotificationReceived", row, CancellationToken.None);

        sut.Notification.Sent[$"studio:{studioId}"].Should().ContainSingle().Which.Args.Should().ContainSingle()
            .Which.Should().BeSameAs(row);

        (string artistMethod, object?[] artistArgs) =
            sut.Notification.Sent[$"studio-artists:{studioId}"].Should().ContainSingle().Subject;
        artistMethod.Should().Be("NotificationReceived");
        ShouldBeTheSignalOnly(artistArgs.Should().ContainSingle().Subject, rowId, sentAt);

        (string clientMethod, object?[] clientArgs) =
            sut.Notification.Sent[$"studio-clients:{studioId}"].Should().ContainSingle().Subject;
        clientMethod.Should().Be("NotificationReceived");
        ShouldBeTheSignalOnly(clientArgs.Should().ContainSingle().Subject, rowId, sentAt);

        sut.Schedule.Sent.Should().BeEmpty();
        sut.Design.Sent.Should().BeEmpty();
    }

    /// <summary>The row itself must never reach the artists' group, whatever else the event carries.</summary>
    [Fact]
    public async Task ANotificationRow_IsNeverSentToTheArtistsGroup()
    {
        Guid studioId = Guid.NewGuid();
        NotificationLogResponse row = Row(Guid.NewGuid(), new DateTime(2026, 12, 8, 9, 0, 0, DateTimeKind.Utc));
        Sut sut = Build();

        await sut.Notifier.NotifyStudioAsync(studioId, "NotificationReceived", row, CancellationToken.None);

        IEnumerable<object?> sentToArtists = sut.Notification.Sent[$"studio-artists:{studioId}"].SelectMany(s => s.Args);
        sentToArtists.Should().NotContain(arg => arg is NotificationLogResponse);
        sentToArtists.Should().NotContain(arg => ReferenceEquals(arg, row));
    }

    [Fact]
    public async Task ANotificationEvent_WithAnotherPayloadShape_GivesArtistsAndClientsNoPayloadAtAll()
    {
        Guid studioId = Guid.NewGuid();
        Sut sut = Build();

        await sut.Notifier.NotifyStudioAsync(
            studioId, "NotificationReceived", new { body = "Arta Client paid" }, CancellationToken.None);

        sut.Notification.Sent[$"studio-artists:{studioId}"].Should().ContainSingle().Which.Args.Should().BeEmpty();
        sut.Notification.Sent[$"studio-clients:{studioId}"].Should().ContainSingle().Which.Args.Should().BeEmpty();
    }

    /// <summary>Each event is sent once to each of the studio's three groups and to no other group.</summary>
    [Theory]
    [InlineData("AppointmentCreated")]
    [InlineData("AppointmentUpdated")]
    [InlineData("DesignUploaded")]
    [InlineData("NotificationReceived")]
    public async Task EveryEvent_ReachesExactlyTheThreeGroupsOfTheStudio_Once(string eventName)
    {
        Guid studioId = Guid.NewGuid();
        Sut sut = Build();
        object payload = eventName == "NotificationReceived" ? Row(Guid.NewGuid(), DateTime.UtcNow) : new { };

        await sut.Notifier.NotifyStudioAsync(studioId, eventName, payload, CancellationToken.None);

        Dictionary<string, List<(string Method, object?[] Args)>> sent = sut.Schedule.Sent
            .Concat(sut.Design.Sent)
            .Concat(sut.Notification.Sent)
            .ToDictionary(g => g.Key, g => g.Value);
        sent.Keys.Should().BeEquivalentTo(
            [$"studio:{studioId}", $"studio-artists:{studioId}", $"studio-clients:{studioId}"]);
        sent.Values.Should().OnlyContain(list => list.Count == 1 && list[0].Method == eventName);
    }

    [Fact]
    public async Task NoEvent_ReachesAnotherStudiosGroups()
    {
        Guid studioId = Guid.NewGuid();
        Sut sut = Build();

        await sut.Notifier.NotifyStudioAsync(studioId, "AppointmentCreated", new { }, CancellationToken.None);
        await sut.Notifier.NotifyStudioAsync(studioId, "NotificationReceived", Row(Guid.NewGuid(), DateTime.UtcNow), CancellationToken.None);

        IEnumerable<string> groups = sut.Schedule.Sent.Keys.Concat(sut.Notification.Sent.Keys);
        groups.Should().OnlyContain(g => g.EndsWith(studioId.ToString()));
    }

    [Fact]
    public async Task AdminNotices_GoToTheAdminGroup_NotToAStudio()
    {
        Sut sut = Build();

        await sut.Notifier.NotifyAdminsAsync("NotificationReceived", new { }, CancellationToken.None);

        sut.Notification.Sent.Keys.Should().BeEquivalentTo(["platform:admin-notifications"]);
    }
}
