namespace RoomMate.Domain.DTO.RequestModel;

/// <summary>
/// Gắn token FCM của thiết bị vào phiên đăng nhập hiện tại. RefreshToken cho biết đang là phiên (thiết bị) nào, nên mỗi thiết bị
/// nhận thông báo riêng; đăng xuất (thu hồi refresh token) là thôi nhận. Platform: Android, Ios, Web.
/// </summary>
public record PushTokenRequest(string? RefreshToken, string? FcmToken, string? Platform);

/// <summary>Bỏ token FCM của thiết bị (ví dụ người dùng tắt quyền thông báo trên máy).</summary>
public record RemovePushTokenRequest(string? RefreshToken);

/// <summary>FR-NOTI-03: các loại thông báo đẩy muốn tắt; thông báo trong app vẫn lưu.</summary>
public record NotificationSettingsRequest(List<string>? MutedTypes);
