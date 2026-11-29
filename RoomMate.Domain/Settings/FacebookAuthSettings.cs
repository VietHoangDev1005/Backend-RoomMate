namespace RoomMate.Domain.Settings;

/// <summary>
/// Đăng nhập bằng Facebook (FR-AUTH-10). Mục "FacebookAuth" trong appsettings; AppId, AppSecret lấy ở Meta for Developers → My Apps →
/// App settings → Basic. AppSecret là bí mật: chỉ để trong appsettings.Development.json hoặc biến môi trường (FacebookAuth__AppSecret),
/// không commit và không gửi cho client.
/// </summary>
public class FacebookAuthSettings
{
    public string AppId { get; set; } = "";

    public string AppSecret { get; set; } = "";

    /// <summary>Phiên bản Graph API dùng để kiểm tra token.</summary>
    public string GraphVersion { get; set; } = "v27.0";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(AppId) && !string.IsNullOrWhiteSpace(AppSecret);
}
