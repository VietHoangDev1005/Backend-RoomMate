using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;

namespace RoomMate.Presentation.Controllers;

/// <summary>Trung tâm thông báo (FR-NOTI-01), token FCM theo thiết bị (FR-NOTI-02), bật/tắt từng loại đẩy (FR-NOTI-03).</summary>
[ApiController]
[Authorize]
public sealed class NotificationsController(INotificationService notifications) : ControllerBase
{
    /// <summary>Thông báo mới nhất trước; tải tiếp bằng before = nextBefore của trang trước.</summary>
    [HttpGet("api/notifications")]
    [ProducesResponseType<NotificationPageResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get([FromQuery] Guid? before, [FromQuery] int limit = 20, CancellationToken ct = default) =>
        Ok(await notifications.GetPageAsync(UserId(), before, limit, ct));

    [HttpGet("api/notifications/unread-count")]
    [ProducesResponseType<UnreadCountResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UnreadCount(CancellationToken ct) => Ok(await notifications.GetUnreadCountAsync(UserId(), ct));

    [HttpPost("api/notifications/{id:guid}/read")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> MarkRead(Guid id, CancellationToken ct)
    {
        await notifications.MarkReadAsync(UserId(), id, ct);
        return NoContent();
    }

    [HttpPost("api/notifications/read-all")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> MarkAllRead(CancellationToken ct)
    {
        await notifications.MarkAllReadAsync(UserId(), ct);
        return NoContent();
    }

    /// <summary>Gắn token FCM của thiết bị: { refreshToken của phiên này, fcmToken, platform: Android|Ios|Web }.</summary>
    [HttpPut("api/users/me/push-token")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> RegisterPushToken(PushTokenRequest request, CancellationToken ct)
    {
        await notifications.RegisterPushTokenAsync(UserId(), request, ct);
        return NoContent();
    }

    [HttpDelete("api/users/me/push-token")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> RemovePushToken(RemovePushTokenRequest request, CancellationToken ct)
    {
        await notifications.RemovePushTokenAsync(UserId(), request, ct);
        return NoContent();
    }

    [HttpGet("api/users/me/notification-settings")]
    [ProducesResponseType<NotificationSettingsResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetSettings(CancellationToken ct) => Ok(await notifications.GetSettingsAsync(UserId(), ct));

    /// <summary>{ mutedTypes: [...] } các loại không muốn nhận đẩy; thông báo trong app vẫn lưu.</summary>
    [HttpPut("api/users/me/notification-settings")]
    [ProducesResponseType<NotificationSettingsResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateSettings(NotificationSettingsRequest request, CancellationToken ct) =>
        Ok(await notifications.UpdateSettingsAsync(UserId(), request, ct));

    private Guid UserId() => Guid.Parse(User.FindFirst("sub")!.Value);
}
