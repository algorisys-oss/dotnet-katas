using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections.Client;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Solution;
using Xunit;

namespace Tests;

public class SignalRAppTests : IAsyncLifetime
{
    private WebApplication _app = null!;
    private TestServer _server = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        SignalRApp.Configure(builder.Services);

        _app = builder.Build();
        _app.UseRouting();
        SignalRApp.MapEndpoints(_app);

        await _app.StartAsync();
        _server = _app.GetTestServer();
    }

    public async Task DisposeAsync() => await _app.DisposeAsync();

    private HubConnection BuildClient()
    {
        return new HubConnectionBuilder()
            .WithUrl(_server.BaseAddress + "hubs/chat", o =>
            {
                o.HttpMessageHandlerFactory = _ => _server.CreateHandler();
                o.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.LongPolling;
            })
            .Build();
    }

    [Fact]
    public async Task Client_receives_welcome_on_connect()
    {
        var client = BuildClient();
        var welcomeReceived = new TaskCompletionSource<string>();
        client.On<string>("Welcome", connectionId => welcomeReceived.SetResult(connectionId));

        await client.StartAsync();

        var got = await welcomeReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(string.IsNullOrEmpty(got));

        await client.DisposeAsync();
    }

    [Fact]
    public async Task Broadcast_reaches_all_connected_clients()
    {
        var clientA = BuildClient();
        var clientB = BuildClient();
        var seenA = new TaskCompletionSource<(string user, string msg)>();
        var seenB = new TaskCompletionSource<(string user, string msg)>();
        clientA.On<string, string>("ReceiveMessage", (u, m) => seenA.TrySetResult((u, m)));
        clientB.On<string, string>("ReceiveMessage", (u, m) => seenB.TrySetResult((u, m)));

        await clientA.StartAsync();
        await clientB.StartAsync();

        await clientA.InvokeAsync("BroadcastAsync", "alex", "hi everyone");

        var resultA = await seenA.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var resultB = await seenB.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(("alex", "hi everyone"), resultA);
        Assert.Equal(("alex", "hi everyone"), resultB);

        await clientA.DisposeAsync();
        await clientB.DisposeAsync();
    }

    [Fact]
    public async Task Group_isolation_only_room_members_get_the_message()
    {
        var inRoom = BuildClient();
        var outOfRoom = BuildClient();
        var seenIn = new TaskCompletionSource<(string, string)>();
        var seenOut = new TaskCompletionSource<(string, string)>();
        inRoom.On<string, string>("ReceiveMessage", (u, m) => seenIn.TrySetResult((u, m)));
        outOfRoom.On<string, string>("ReceiveMessage", (u, m) => seenOut.TrySetResult((u, m)));

        await inRoom.StartAsync();
        await outOfRoom.StartAsync();
        await inRoom.InvokeAsync("JoinRoomAsync", "chai-lovers");
        await inRoom.InvokeAsync("SendToRoomAsync", "chai-lovers", "priya", "anyone for cutting chai?");

        var got = await seenIn.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(("priya", "anyone for cutting chai?"), got);

        // out-of-room client never received it.
        var didOutGet = await Task.WhenAny(seenOut.Task, Task.Delay(500)) == seenOut.Task;
        Assert.False(didOutGet);

        await inRoom.DisposeAsync();
        await outOfRoom.DisposeAsync();
    }
}
