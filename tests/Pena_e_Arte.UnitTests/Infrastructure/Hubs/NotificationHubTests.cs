using Microsoft.AspNetCore.SignalR;
using NSubstitute;
using Pena_e_Arte.Infrastructure.Hubs;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Infrastructure.Hubs;

/// <summary>
/// What is particular to NotificationHub: the admin group joined on connect. JoinStudio and
/// LeaveStudio are shared by the three studio hubs and tested per role in StudioGroupHubTests.
/// </summary>
public class NotificationHubTests
{
    private static NotificationHub Build(IGroupManager groups, Guid? tenantId, string role) =>
        new(new ListLogger<NotificationHub>())
        {
            Context = FakeHubCallerContext.Build("conn-1", tenantId, role),
            Groups = groups,
        };

    [Fact]
    public async Task OnConnectedAsync_AdminRole_JoinsPlatformAdminNotificationsGroup()
    {
        IGroupManager groups = Substitute.For<IGroupManager>();
        NotificationHub hub = Build(groups, tenantId: null, role: "admin");

        await hub.OnConnectedAsync();

        await groups.Received(1)
            .AddToGroupAsync("conn-1", "platform:admin-notifications", Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("client")]
    [InlineData("artist")]
    [InlineData("owner")]
    public async Task OnConnectedAsync_NonAdminRole_JoinsNoGroupOnConnect(string role)
    {
        IGroupManager groups = Substitute.For<IGroupManager>();
        NotificationHub hub = Build(groups, Guid.NewGuid(), role);

        await hub.OnConnectedAsync();

        await groups.DidNotReceiveWithAnyArgs().AddToGroupAsync(default!, default!, default);
    }
}
