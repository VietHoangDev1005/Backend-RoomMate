namespace RoomMate.Domain.Settings;

/// <summary>
/// Đăng nhập bằng Google (FR-AUTH-10). Mục "GoogleAuth" trong appsettings; Client ID lấy ở Google Cloud Console → Google Auth Platform →
/// Clients. Client ID không phải bí mật; backend không cần Client Secret (kiểm tra ID token bằng khóa công khai của Google).
/// </summary>
public class GoogleAuthSettings
{
    /// <summary>Client loại Web application: bắt buộc (web React, và app Flutter đặt làm serverClientId).</summary>
    public string WebClientId { get; set; } = "";

    /// <summary>Client loại Android: tùy chọn.</summary>
    public string AndroidClientId { get; set; } = "";

    /// <summary>Các audience được chấp nhận của ID token.</summary>
    public List<string> ClientIds => new[] { WebClientId, AndroidClientId }.Where(id => !string.IsNullOrWhiteSpace(id)).ToList();

    public bool IsConfigured => !string.IsNullOrWhiteSpace(WebClientId);
}
