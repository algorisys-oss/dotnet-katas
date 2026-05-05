using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;

namespace Solution;

public class ChatHub : Hub
{
    // Broadcast to everyone connected.
    public Task BroadcastAsync(string user, string message) =>
        Clients.All.SendAsync("ReceiveMessage", user, message);

    // Send to a specific group only — the room model.
    public Task SendToRoomAsync(string room, string user, string message) =>
        Clients.Group(room).SendAsync("ReceiveMessage", user, message);

    // Join / leave a group on the current connection.
    public Task JoinRoomAsync(string room) =>
        Groups.AddToGroupAsync(Context.ConnectionId, room);

    public Task LeaveRoomAsync(string room) =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, room);

    // The hub emits connect / disconnect lifecycle hooks too.
    public override async Task OnConnectedAsync()
    {
        await Clients.Caller.SendAsync("Welcome", Context.ConnectionId);
        await base.OnConnectedAsync();
    }
}

public static class SignalRApp
{
    public static void Configure(IServiceCollection services) =>
        services.AddSignalR();

    public static void MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapHub<ChatHub>("/hubs/chat");
}
