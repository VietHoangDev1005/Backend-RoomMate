using System.Collections.Concurrent;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using RoomMate.Application.ServiceInterfaces;

namespace RoomMate.Presentation.Realtime;

/// <summary>
/// Kênh realtime duy nhất của app và web (/hubs/realtime, cần access token). Server chỉ đẩy sự kiện xuống: "notification",
/// sau này "message", "read"; mọi thao tác ghi đi qua REST API để dùng chung kiểm tra quyền và business rule.
/// Web/app gửi token qua query access_token khi kết nối WebSocket.
/// </summary>
[Authorize]
public sealed class RealtimeHub(PresenceTracker presence) : Hub
{
    public static string UserGroup(Guid userId) => $"user:{userId}";

    public override async Task OnConnectedAsync()
    {
        var userId = UserId();
        await Groups.AddToGroupAsync(Context.ConnectionId, UserGroup(userId));
        presence.Connected(userId);
        await base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        presence.Disconnected(UserId());
        return base.OnDisconnectedAsync(exception);
    }

    private Guid UserId() => Guid.Parse(Context.User!.FindFirst("sub")!.Value);
}

/// <summary>
/// Đếm kết nối realtime theo người dùng để biết ai đang mở app (FR-CHAT-03: chỉ đẩy tin nhắn khi app không mở).
/// shortcut: đếm trong bộ nhớ một instance; chạy nhiều instance thì chuyển sang Redis.
/// </summary>
public sealed class PresenceTracker
{
    private readonly ConcurrentDictionary<Guid, int> connections = new();

    public void Connected(Guid userId) => connections.AddOrUpdate(userId, 1, (_, n) => n + 1);

    public void Disconnected(Guid userId)
    {
        if (connections.AddOrUpdate(userId, 0, (_, n) => Math.Max(0, n - 1)) == 0) connections.TryRemove(new KeyValuePair<Guid, int>(userId, 0));
    }

    public bool IsOnline(Guid userId) => connections.TryGetValue(userId, out var n) && n > 0;
}

public sealed class SignalRRealtimePublisher(IHubContext<RealtimeHub> hub, PresenceTracker presence) : IRealtimePublisher
{
    public Task SendToUserAsync(Guid userId, string eventName, object payload, CancellationToken ct) =>
        hub.Clients.Group(RealtimeHub.UserGroup(userId)).SendAsync(eventName, payload, ct);

    public bool IsOnline(Guid userId) => presence.IsOnline(userId);
}
