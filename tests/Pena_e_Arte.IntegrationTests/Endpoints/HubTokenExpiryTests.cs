using System.Diagnostics;
using System.IdentityModel.Tokens.Jwt;
using System.Net.WebSockets;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using Pena_e_Arte.API.Extensions;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Hubs;

namespace Pena_e_Arte.IntegrationTests.Endpoints;

/// <summary>
/// RT4 (10 Dec 2026): a hub connection no longer outlives its access token. The real hub mapping
/// (<see cref="HubEndpointExtensions.MapAppHubs"/>) and the real JWT bearer setup, over a WebSocket opened the way the
/// production app opens it (no negotiate, the token in <c>access_token</c>), speaking SignalR's JSON protocol by hand
/// (no SignalR client package in the tests). A connection is closed by the server when its token expires; a new one
/// with a fresh token connects and joins its studio group again; a connection whose token is still valid stays open.
/// </summary>
public class HubTokenExpiryTests
{
    private const string SigningKey = "rt4-hub-expiry-test-signing-key-at-least-32b!";
    private const string Issuer = "test-issuer";
    private const string Audience = "test-audience";
    private const char RecordSeparator = '\u001e';

    private static readonly Guid StudioId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();

    [Fact]
    public async Task A_connection_is_closed_when_its_token_expires_and_a_fresh_token_reconnects_and_joins_again()
    {
        using IHost host = await BuildHost();
        TestServer server = host.GetTestServer();

        using HubSocket expiring = await ConnectAsync(server, "/hubs/schedule", Token(TimeSpan.FromSeconds(3)));
        using HubSocket lasting = await ConnectAsync(server, "/hubs/schedule", Token(TimeSpan.FromMinutes(15)));

        Stopwatch watch = Stopwatch.StartNew();
        string closedBy = await WaitForCloseAsync(expiring, TimeSpan.FromSeconds(15));
        watch.Stop();

        closedBy.Should().Be("closed, reconnect allowed",
            "the server closes a connection whose access token has expired, and lets the app's automatic reconnect run");
        watch.Elapsed.Should().BeGreaterThan(TimeSpan.FromSeconds(1.5), "not before the token expires");
        lasting.Socket.State.Should().Be(WebSocketState.Open, "a connection whose token is still valid stays open");
        (await InvokeJoinStudioAsync(lasting, "1")).Should().BeTrue();

        // The app reconnects with its current (renewed) token and joins its studio group again.
        using HubSocket reconnected = await ConnectAsync(server, "/hubs/schedule", Token(TimeSpan.FromMinutes(15)));
        (await InvokeJoinStudioAsync(reconnected, "2")).Should().BeTrue("RT2's re-join runs on every connect");

        // And the new connection hears the studio's events again.
        await host.Services.GetRequiredService<IHubContext<ScheduleHub>>()
            .Clients.Group(StudioGroups.Owners(StudioId)).SendAsync("AppointmentCreated");
        (await ReceiveInvocationAsync(reconnected, TimeSpan.FromSeconds(10))).Should().Be("AppointmentCreated");
    }

    [Theory]
    [InlineData("/hubs/schedule")]
    [InlineData("/hubs/design")]
    [InlineData("/hubs/notification")]
    [InlineData("/hubs/support")]
    [InlineData("/hubs/chat")]
    public async Task Every_hub_closes_at_token_expiry(string hub)
    {
        using IHost host = await BuildHost();
        using HubSocket socket = await ConnectAsync(host.GetTestServer(), hub, Token(TimeSpan.FromSeconds(2)));

        (await WaitForCloseAsync(socket, TimeSpan.FromSeconds(15))).Should().Be("closed, reconnect allowed");
    }

    [Fact]
    public async Task The_traffic_hub_closes_at_token_expiry_too()
    {
        using IHost host = await BuildHost();
        using HubSocket socket = await ConnectAsync(host.GetTestServer(), "/hubs/traffic",
            Token(TimeSpan.FromSeconds(2), role: "admin"));

        (await WaitForCloseAsync(socket, TimeSpan.FromSeconds(15))).Should().Be("closed, reconnect allowed");
    }

    // ── helpers ─────────────────────────────────────────────────────────────────────────────────────────────────

    private static string Token(TimeSpan lifetime, string role = "owner")
    {
        DateTime now = DateTime.UtcNow;
        JwtSecurityToken token = new(
            issuer: Issuer,
            audience: Audience,
            claims:
            [
                new Claim(JwtRegisteredClaimNames.Sub, UserId.ToString()),
                new Claim(ClaimTypes.Role, role),
                new Claim("tenant_id", StudioId.ToString()),
            ],
            notBefore: now.AddMinutes(-1),
            expires: now.Add(lifetime),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey)), SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static async Task<HubSocket> ConnectAsync(TestServer server, string hub, string token)
    {
        WebSocketClient client = server.CreateWebSocketClient();
        HubSocket socket = new(await client.ConnectAsync(
            new Uri($"ws://localhost{hub}?access_token={Uri.EscapeDataString(token)}"), CancellationToken.None));
        await SendAsync(socket, """{"protocol":"json","version":1}""");
        string handshake = await ReceiveRecordAsync(socket, TimeSpan.FromSeconds(10));
        handshake.Should().Be("{}", "the handshake succeeds with a valid token");
        return socket;
    }

    private static async Task<bool> InvokeJoinStudioAsync(HubSocket socket, string invocationId)
    {
        await SendAsync(socket, JsonSerializer.Serialize(new
        {
            type = 1,
            invocationId,
            target = "JoinStudio",
            arguments = new[] { StudioId.ToString() },
        }));
        DateTime until = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < until)
        {
            using JsonDocument message = JsonDocument.Parse(await ReceiveRecordAsync(socket, until - DateTime.UtcNow));
            if (message.RootElement.GetProperty("type").GetInt32() == 3
                && message.RootElement.GetProperty("invocationId").GetString() == invocationId)
                return !message.RootElement.TryGetProperty("error", out _);
        }

        return false;
    }

    /// <summary>The target of the next server-to-client invocation (type 1), skipping pings.</summary>
    private static async Task<string?> ReceiveInvocationAsync(HubSocket socket, TimeSpan max)
    {
        DateTime until = DateTime.UtcNow.Add(max);
        while (DateTime.UtcNow < until)
        {
            using JsonDocument message = JsonDocument.Parse(await ReceiveRecordAsync(socket, until - DateTime.UtcNow));
            if (message.RootElement.GetProperty("type").GetInt32() == 1)
                return message.RootElement.GetProperty("target").GetString();
        }

        return null;
    }

    /// <summary>
    /// "closed, reconnect allowed" or "closed, no reconnect" (SignalR's close message, type 7: the JavaScript client's
    /// automatic reconnect runs only when it allows one), "socket closed" (no close message), or "still open" after
    /// <paramref name="max"/>.
    /// </summary>
    private static async Task<string> WaitForCloseAsync(HubSocket socket, TimeSpan max)
    {
        DateTime until = DateTime.UtcNow.Add(max);
        try
        {
            while (DateTime.UtcNow < until)
            {
                string record = await ReceiveRecordAsync(socket, until - DateTime.UtcNow);
                using JsonDocument message = JsonDocument.Parse(record);
                if (message.RootElement.GetProperty("type").GetInt32() == 7)
                    return message.RootElement.TryGetProperty("allowReconnect", out JsonElement allow) && allow.GetBoolean()
                        ? "closed, reconnect allowed"
                        : "closed, no reconnect";
            }
        }
        catch (WebSocketClosedException)
        {
            return "socket closed";
        }
        catch (WebSocketException)
        {
            return "socket closed";
        }
        catch (TimeoutException)
        {
            return "still open";
        }

        return "still open";
    }

    private sealed class WebSocketClosedException : Exception;

    private static async Task SendAsync(HubSocket socket, string json) =>
        await socket.Socket.SendAsync(Encoding.UTF8.GetBytes(json + RecordSeparator), WebSocketMessageType.Text, true, CancellationToken.None);

    /// <summary>The next SignalR record (one JSON message), waiting at most <paramref name="max"/>.</summary>
    private static async Task<string> ReceiveRecordAsync(HubSocket socket, TimeSpan max)
    {
        using CancellationTokenSource timeout = new(max > TimeSpan.Zero ? max : TimeSpan.FromMilliseconds(1));
        byte[] chunk = new byte[4096];
        while (true)
        {
            string text = socket.Buffer.ToString();
            int end = text.IndexOf(RecordSeparator);
            if (end >= 0)
            {
                socket.Buffer.Remove(0, end + 1);
                return text[..end];
            }

            WebSocketReceiveResult result;
            try
            {
                result = await socket.Socket.ReceiveAsync(chunk, timeout.Token);
            }
            catch (OperationCanceledException)
            {
                throw new TimeoutException();
            }

            if (result.MessageType == WebSocketMessageType.Close)
                throw new WebSocketClosedException();
            socket.Buffer.Append(Encoding.UTF8.GetString(chunk, 0, result.Count));
        }
    }

    /// <summary>A hub WebSocket and the text received but not read yet (records can arrive split or together).</summary>
    private sealed class HubSocket(WebSocket socket) : IDisposable
    {
        public WebSocket Socket { get; } = socket;
        public StringBuilder Buffer { get; } = new();

        public void Dispose() => Socket.Dispose();
    }

    private static async Task<IHost> BuildHost()
    {
        IHostBuilder builder = new HostBuilder()
            .ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:SecretKey"] = SigningKey,
                ["Jwt:Issuer"] = Issuer,
                ["Jwt:Audience"] = Audience,
            }))
            .ConfigureWebHost(webBuilder =>
            {
                webBuilder.UseTestServer();
                webBuilder.ConfigureServices((context, services) =>
                {
                    services.AddRouting();
                    services.AddLogging();
                    services.AddSignalR();
                    // The hubs' own dependencies; none of them is used on connect or by JoinStudio.
                    services.AddSingleton(Substitute.For<IAppDbContext>());
                    services.AddSingleton(Substitute.For<ITrafficConnectionCounter>());
                    // The app's own JWT bearer setup (the token from access_token on /hubs) and policies.
                    services.AddApiAuthentication(context.Configuration);
                    services.AddApiAuthorization();
                });
                webBuilder.Configure(app =>
                {
                    app.UseWebSockets();
                    app.UseRouting();
                    app.UseAuthentication();
                    app.UseAuthorization();
                    app.UseEndpoints(endpoints => endpoints.MapAppHubs());
                });
            });

        return await builder.StartAsync();
    }
}
