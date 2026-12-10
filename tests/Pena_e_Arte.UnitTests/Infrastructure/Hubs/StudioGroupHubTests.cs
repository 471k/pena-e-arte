using System.Reflection;
using FluentAssertions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Pena_e_Arte.Infrastructure.Hubs;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Infrastructure.Hubs;

/// <summary>
/// JoinStudio on each of the three studio hubs, per role. Until 7 December 2026 the only check was
/// "is this your studio", so a signed-in client was put in the group that receives every staff payload
/// (other clients' names in notification rows, appointments, payments, designs). Since 8 December 2026
/// an artist has a group of their own too, so that the owners' group (every notification row of the
/// studio) holds owners and admins only.
/// </summary>
public class StudioGroupHubTests
{
    public static TheoryData<string> Hubs => new() { "schedule", "design", "notification" };

    private sealed record Sut(StudioGroupHub Hub, IGroupManager Groups, Func<IReadOnlyList<string>> InformationLogs);

    private static Sut Build(string hub, Guid? tenantId, string[] roles, Guid? userId = null, string connectionId = "conn-1")
    {
        IGroupManager groups = Substitute.For<IGroupManager>();
        HubCallerContext context = FakeHubCallerContext.Build(connectionId, tenantId, roles, userId);

        switch (hub)
        {
            case "schedule":
                {
                    ListLogger<ScheduleHub> logger = new();
                    return new Sut(new ScheduleHub(logger) { Context = context, Groups = groups }, groups,
                        () => logger.Messages(LogLevel.Information).ToList());
                }
            case "design":
                {
                    ListLogger<DesignHub> logger = new();
                    return new Sut(new DesignHub(logger) { Context = context, Groups = groups }, groups,
                        () => logger.Messages(LogLevel.Information).ToList());
                }
            default:
                {
                    ListLogger<NotificationHub> logger = new();
                    return new Sut(new NotificationHub(logger) { Context = context, Groups = groups }, groups,
                        () => logger.Messages(LogLevel.Information).ToList());
                }
        }
    }

    [Theory]
    [MemberData(nameof(Hubs))]
    public async Task AnOwner_JoinsTheirOwnStudiosOwnersGroup(string hub)
    {
        Guid studioId = Guid.NewGuid();
        Sut sut = Build(hub, studioId, ["owner"]);

        await sut.Hub.JoinStudio(studioId.ToString());

        await sut.Groups.Received(1).AddToGroupAsync("conn-1", $"studio:{studioId}", Arg.Any<CancellationToken>());
        await sut.Groups.Received(1).AddToGroupAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        sut.InformationLogs().Should().BeEmpty();
    }

    /// <summary>
    /// The 8 December 2026 split: an artist must never be in the group that receives every
    /// notification row of the studio.
    /// </summary>
    [Theory]
    [MemberData(nameof(Hubs))]
    public async Task AnArtist_NeverJoinsTheOwnersGroup_AndGetsTheArtistsGroupOfTheirOwnStudio(string hub)
    {
        Guid studioId = Guid.NewGuid();
        Sut sut = Build(hub, studioId, ["artist"]);

        await sut.Hub.JoinStudio(studioId.ToString());

        await sut.Groups.DidNotReceive().AddToGroupAsync(Arg.Any<string>(), $"studio:{studioId}", Arg.Any<CancellationToken>());
        await sut.Groups.DidNotReceive().AddToGroupAsync(Arg.Any<string>(), $"studio-clients:{studioId}", Arg.Any<CancellationToken>());
        await sut.Groups.Received(1).AddToGroupAsync("conn-1", $"studio-artists:{studioId}", Arg.Any<CancellationToken>());
        sut.InformationLogs().Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(Hubs))]
    public async Task AnArtistOfAnotherStudio_JoinsNothing(string hub)
    {
        Sut sut = Build(hub, Guid.NewGuid(), ["artist"]);

        await sut.Hub.JoinStudio(Guid.NewGuid().ToString());

        await sut.Groups.DidNotReceiveWithAnyArgs().AddToGroupAsync(default!, default!, default);
        sut.InformationLogs().Should().ContainSingle();
    }

    /// <summary>
    /// An owner who also works as an artist signs in with the owner role (Artist.UserId may be the
    /// owner's account). They join the owners' group, once, and lose nothing.
    /// </summary>
    [Theory]
    [MemberData(nameof(Hubs))]
    public async Task AnOwnerWhoIsAlsoAnArtist_JoinsTheOwnersGroup_NotTheArtistsGroup(string hub)
    {
        Guid studioId = Guid.NewGuid();
        Sut sut = Build(hub, studioId, ["artist", "owner"]);

        await sut.Hub.JoinStudio(studioId.ToString());

        await sut.Groups.Received(1).AddToGroupAsync("conn-1", $"studio:{studioId}", Arg.Any<CancellationToken>());
        await sut.Groups.DidNotReceive().AddToGroupAsync(Arg.Any<string>(), $"studio-artists:{studioId}", Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// The connection after a reconnect is a new one, in no group. Joining again must give the same
    /// group as the first time: the role is read from the claims each time, never remembered or sent.
    /// </summary>
    [Theory]
    [MemberData(nameof(Hubs))]
    public async Task JoiningAgain_AfterAReconnect_GivesTheSameGroupForTheRole(string hub)
    {
        Guid studioId = Guid.NewGuid();
        Sut sut = Build(hub, studioId, ["artist"]);

        await sut.Hub.JoinStudio(studioId.ToString());
        await sut.Hub.JoinStudio(studioId.ToString());

        await sut.Groups.Received(2).AddToGroupAsync("conn-1", $"studio-artists:{studioId}", Arg.Any<CancellationToken>());
        await sut.Groups.DidNotReceive().AddToGroupAsync(Arg.Any<string>(), $"studio:{studioId}", Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// RT3, a rolling deploy: the artist's pod stops, the tab reconnects to a NEW hub instance on another
    /// pod with a new connection id, and calls JoinStudio again (useSignalR's onreconnected). The new pod
    /// knows nothing about the old connection; the join alone puts the new connection in the artists' group.
    /// </summary>
    [Theory]
    [MemberData(nameof(Hubs))]
    public async Task AnArtistReconnectingToAnotherPod_JoinsTheArtistsGroupWithTheNewConnection(string hub)
    {
        Guid studioId = Guid.NewGuid();
        Guid userId = Guid.NewGuid();
        Sut oldPod = Build(hub, studioId, ["artist"], userId, connectionId: "conn-old-pod");
        await oldPod.Hub.JoinStudio(studioId.ToString());

        Sut newPod = Build(hub, studioId, ["artist"], userId, connectionId: "conn-new-pod");
        await newPod.Hub.JoinStudio(studioId.ToString());

        await newPod.Groups.Received(1).AddToGroupAsync("conn-new-pod", $"studio-artists:{studioId}", Arg.Any<CancellationToken>());
        await newPod.Groups.DidNotReceive().AddToGroupAsync(Arg.Any<string>(), $"studio:{studioId}", Arg.Any<CancellationToken>());
        newPod.InformationLogs().Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(Hubs))]
    public async Task AnOwnerOfAnotherStudio_IsRefused_AndTheRefusalIsLoggedWithIdsOnly(string hub)
    {
        Guid ownStudioId = Guid.NewGuid();
        Guid otherStudioId = Guid.NewGuid();
        Guid userId = Guid.NewGuid();
        Sut sut = Build(hub, ownStudioId, ["owner"], userId);

        await sut.Hub.JoinStudio(otherStudioId.ToString());

        await sut.Groups.DidNotReceiveWithAnyArgs().AddToGroupAsync(default!, default!, default);
        string line = sut.InformationLogs().Should().ContainSingle().Subject;
        line.Should().Contain(userId.ToString()).And.Contain(ownStudioId.ToString()).And.Contain(otherStudioId.ToString());
    }

    /// <summary>The leak this closes: a client must never be in the group that receives payloads.</summary>
    [Theory]
    [MemberData(nameof(Hubs))]
    public async Task AClient_NeverJoinsAStaffGroup_AndGetsTheSignalsGroupOfTheirOwnStudio(string hub)
    {
        Guid studioId = Guid.NewGuid();
        Sut sut = Build(hub, studioId, ["client"]);

        await sut.Hub.JoinStudio(studioId.ToString());

        await sut.Groups.DidNotReceive().AddToGroupAsync(Arg.Any<string>(), $"studio:{studioId}", Arg.Any<CancellationToken>());
        await sut.Groups.DidNotReceive().AddToGroupAsync(Arg.Any<string>(), $"studio-artists:{studioId}", Arg.Any<CancellationToken>());
        await sut.Groups.Received(1).AddToGroupAsync("conn-1", $"studio-clients:{studioId}", Arg.Any<CancellationToken>());
    }

    [Theory]
    [MemberData(nameof(Hubs))]
    public async Task AClientOfAnotherStudio_JoinsNothing(string hub)
    {
        Sut sut = Build(hub, Guid.NewGuid(), ["client"]);

        await sut.Hub.JoinStudio(Guid.NewGuid().ToString());

        await sut.Groups.DidNotReceiveWithAnyArgs().AddToGroupAsync(default!, default!, default);
        sut.InformationLogs().Should().ContainSingle();
    }

    [Theory]
    [MemberData(nameof(Hubs))]
    public async Task AnAdmin_JoinsAnyStudiosOwnersGroup(string hub)
    {
        Guid otherStudioId = Guid.NewGuid();
        Sut sut = Build(hub, tenantId: null, ["admin"]);

        await sut.Hub.JoinStudio(otherStudioId.ToString());

        await sut.Groups.Received(1).AddToGroupAsync("conn-1", $"studio:{otherStudioId}", Arg.Any<CancellationToken>());
    }

    [Theory]
    [MemberData(nameof(Hubs))]
    public async Task ATenantIdWithoutARole_JoinsNothing(string hub)
    {
        Guid studioId = Guid.NewGuid();
        Sut sut = Build(hub, studioId, []);

        await sut.Hub.JoinStudio(studioId.ToString());

        await sut.Groups.DidNotReceiveWithAnyArgs().AddToGroupAsync(default!, default!, default);
    }

    [Theory]
    [MemberData(nameof(Hubs))]
    public async Task AMalformedStudioId_DoesNotThrow_JoinsNothing_AndLeavesNothing(string hub)
    {
        Sut sut = Build(hub, Guid.NewGuid(), ["owner"]);

        Func<Task> join = () => sut.Hub.JoinStudio("not-a-guid");
        Func<Task> leave = () => sut.Hub.LeaveStudio("not-a-guid");

        await join.Should().NotThrowAsync();
        await leave.Should().NotThrowAsync();
        await sut.Groups.DidNotReceiveWithAnyArgs().AddToGroupAsync(default!, default!, default);
        await sut.Groups.DidNotReceiveWithAnyArgs().RemoveFromGroupAsync(default!, default!, default);
    }

    [Theory]
    [MemberData(nameof(Hubs))]
    public async Task LeaveStudio_RemovesTheConnectionFromAllThreeGroups(string hub)
    {
        Guid studioId = Guid.NewGuid();
        Sut sut = Build(hub, studioId, ["client"]);

        await sut.Hub.LeaveStudio(studioId.ToString());

        await sut.Groups.Received(1).RemoveFromGroupAsync("conn-1", $"studio:{studioId}", Arg.Any<CancellationToken>());
        await sut.Groups.Received(1).RemoveFromGroupAsync("conn-1", $"studio-artists:{studioId}", Arg.Any<CancellationToken>());
        await sut.Groups.Received(1).RemoveFromGroupAsync("conn-1", $"studio-clients:{studioId}", Arg.Any<CancellationToken>());
    }

    // ── Source guards ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Every hub that offers JoinStudio gets it from <see cref="StudioGroupHub"/>, so there is exactly one
    /// implementation and it is the one that calls the role check. A hub that declares its own JoinStudio
    /// (the shape that let the role check go missing on three hubs) fails here.
    /// </summary>
    [Fact]
    public void EveryJoinStudio_IsTheSharedOne()
    {
        Assembly infrastructure = typeof(StudioGroupHub).Assembly;
        List<Type> hubs = infrastructure.GetTypes()
            .Where(t => typeof(Hub).IsAssignableFrom(t) && !t.IsAbstract)
            .ToList();

        hubs.Should().Contain([typeof(ScheduleHub), typeof(DesignHub), typeof(NotificationHub)]);

        foreach (Type hub in hubs)
        {
            MethodInfo? join = hub.GetMethod("JoinStudio", BindingFlags.Public | BindingFlags.Instance);
            if (join is null) continue;

            join.DeclaringType.Should().Be(typeof(StudioGroupHub),
                $"{hub.Name}.JoinStudio must be the shared one that checks the caller's role");
        }

        typeof(ScheduleHub).Should().BeAssignableTo<StudioGroupHub>();
        typeof(DesignHub).Should().BeAssignableTo<StudioGroupHub>();
        typeof(NotificationHub).Should().BeAssignableTo<StudioGroupHub>();
    }

    /// <summary>
    /// A studio group's name is built in one place. Any other file in the hubs or the notifier that
    /// spells "studio:" could add a connection to it, or push to it, without going through the rule.
    /// </summary>
    [Fact]
    public void TheStudioGroupNames_AreBuiltOnlyInStudioGroups()
    {
        string root = FindRepoRoot();
        string hubsDir = Path.Combine(root, "Pena_e_Arte.Infrastructure", "Hubs");
        List<string> files = Directory.GetFiles(hubsDir, "*.cs").ToList();
        files.Add(Path.Combine(root, "Pena_e_Arte.Infrastructure", "Services", "RealtimeNotifier.cs"));

        files.Should().Contain(f => Path.GetFileName(f) == "StudioGroups.cs");

        foreach (string file in files.Where(f => Path.GetFileName(f) != "StudioGroups.cs"))
        {
            string source = File.ReadAllText(file);
            source.Should().NotContain("\"studio:", $"{Path.GetFileName(file)} must use StudioGroups.Owners(...)");
            source.Should().NotContain("\"studio-artists:", $"{Path.GetFileName(file)} must use StudioGroups.Artists(...)");
            source.Should().NotContain("\"studio-clients:", $"{Path.GetFileName(file)} must use StudioGroups.ClientSignals(...)");
        }

        string join = File.ReadAllText(Path.Combine(hubsDir, "StudioGroupHub.cs"));
        join.Should().Contain("StudioGroups.ResolveAudience(Context.User, requestedStudioId)");
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Pena_e_Arte.Application")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found.");
    }
}
