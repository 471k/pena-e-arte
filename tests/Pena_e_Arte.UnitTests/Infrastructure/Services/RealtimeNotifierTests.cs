using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.SignalR;
using NSubstitute;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Infrastructure.Hubs;
using Pena_e_Arte.Infrastructure.Services;

namespace Pena_e_Arte.UnitTests.Infrastructure.Services;

/// <summary>
/// A studio event goes to two audiences: staff get the payload, the studio's clients get the event
/// name and nothing about anyone. These tests read what each group was actually sent.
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

    [Fact]
    public async Task AScheduleEvent_GivesStaffThePayload_AndClientsTheNameOnly()
    {
        Guid studioId = Guid.NewGuid();
        Sut sut = Build();
        object payload = new { ClientName = "Arta Client", Price = 120m };

        await sut.Notifier.NotifyStudioAsync(studioId, "AppointmentCreated", payload, CancellationToken.None);

        (string method, object?[] args) = sut.Schedule.Sent[$"studio:{studioId}"].Should().ContainSingle().Subject;
        method.Should().Be("AppointmentCreated");
        args.Should().ContainSingle().Which.Should().BeSameAs(payload);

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
    public async Task ADesignEvent_GoesThroughTheDesignHub_ToBothAudiences(string eventName)
    {
        Guid studioId = Guid.NewGuid();
        Sut sut = Build();
        object payload = new { designId = Guid.NewGuid() };

        await sut.Notifier.NotifyStudioAsync(studioId, eventName, payload, CancellationToken.None);

        sut.Design.Sent[$"studio:{studioId}"].Should().ContainSingle().Which.Args.Should().ContainSingle()
            .Which.Should().BeSameAs(payload);
        sut.Design.Sent[$"studio-clients:{studioId}"].Should().ContainSingle().Which.Args.Should().BeEmpty();
        sut.Schedule.Sent.Should().BeEmpty();
    }

    /// <summary>
    /// The row a reminder job pushes carries the client's name and the message text. Staff get it.
    /// The clients' group gets the row's id and time only, which is what the app needs to ask the API
    /// whether the row is in this person's own list.
    /// </summary>
    [Fact]
    public async Task ANotification_GivesStaffTheRow_AndClientsOnlyItsIdAndTime()
    {
        Guid studioId = Guid.NewGuid();
        Guid rowId = Guid.NewGuid();
        DateTime sentAt = new(2026, 12, 7, 18, 30, 0, DateTimeKind.Utc);
        NotificationLogResponse row = Row(rowId, sentAt);
        Sut sut = Build();

        await sut.Notifier.NotifyStudioAsync(studioId, "NotificationReceived", row, CancellationToken.None);

        sut.Notification.Sent[$"studio:{studioId}"].Should().ContainSingle().Which.Args.Should().ContainSingle()
            .Which.Should().BeSameAs(row);

        object? signal = sut.Notification.Sent[$"studio-clients:{studioId}"].Should().ContainSingle()
            .Which.Args.Should().ContainSingle().Subject;
        signal.Should().BeOfType<RealtimeNotifier.ClientNotificationSignal>();

        // As SignalR's JSON protocol writes it (camelCase): exactly two properties, and no text of the row.
        string json = JsonSerializer.Serialize(signal, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using JsonDocument doc = JsonDocument.Parse(json);
        doc.RootElement.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(["id", "sentAt"]);
        doc.RootElement.GetProperty("id").GetGuid().Should().Be(rowId);
        doc.RootElement.GetProperty("sentAt").GetDateTime().Should().Be(sentAt);
        json.Should().NotContain("Arta").And.NotContain("session").And.NotContain("Reminder");
    }

    [Fact]
    public async Task ANotificationEvent_WithAnotherPayloadShape_GivesClientsNoPayloadAtAll()
    {
        Guid studioId = Guid.NewGuid();
        Sut sut = Build();

        await sut.Notifier.NotifyStudioAsync(
            studioId, "NotificationReceived", new { body = "Arta Client paid" }, CancellationToken.None);

        sut.Notification.Sent[$"studio-clients:{studioId}"].Should().ContainSingle().Which.Args.Should().BeEmpty();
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
