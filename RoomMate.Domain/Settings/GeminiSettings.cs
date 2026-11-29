namespace RoomMate.Domain.Settings;

/// <summary>
/// Gemini API cho FR-AI (mục "Gemini" trong appsettings). ApiKey là bí mật: chỉ để trong appsettings.Development.json hoặc biến
/// môi trường Gemini__ApiKey, không commit (NFR-08). Lấy key ở Google AI Studio → Get API key.
/// Đo ngày 28/11/2026 trên gói miễn phí: gemini-3.5-flash-lite ~1 giây, gemini-3.1-flash-lite ~1,5 giây, cả hai trích đúng bộ lọc JSON;
/// gemini-3.5-flash lúc cao điểm mất 23-36 giây (vượt timeout 10 giây của BR-73); gemini-2.5-flash không còn cấp cho tài khoản mới.
/// Model ghi rõ phiên bản (không dùng bí danh "-latest") để kết quả không tự đổi khi Google cập nhật.
/// </summary>
public class GeminiSettings
{
    public string ApiKey { get; set; } = "";

    public string BaseUrl { get; set; } = "https://generativelanguage.googleapis.com/v1beta/";

    public string Model { get; set; } = "gemini-3.5-flash-lite";

    /// <summary>Model dự phòng khi model chính quá tải (503) hoặc hết hạn mức (429).</summary>
    public string FallbackModel { get; set; } = "gemini-3.1-flash-lite";

    /// <summary>BR-73: quá 10 giây thì chuyển sang cách làm thường.</summary>
    public int TimeoutSeconds { get; set; } = 10;

    /// <summary>BR-70: lượt mỗi ngày (giờ Việt Nam) của người đã đăng nhập.</summary>
    public int DailySearchLimit { get; set; } = 20;

    public int DailyMeterReadLimit { get; set; } = 30;

    public int DailyDescriptionLimit { get; set; } = 10;

    /// <summary>BR-70: Khách chỉ dùng tìm kiếm AI, 5 lượt mỗi thiết bị và 20 lượt mỗi IP mỗi ngày.</summary>
    public int GuestDailySearchPerDevice { get; set; } = 5;

    public int GuestDailySearchPerIp { get; set; } = 20;

    /// <summary>BR-74: câu tìm kiếm trùng trong 30 ngày dùng lại bộ lọc đã lưu.</summary>
    public int SearchCacheDays { get; set; } = 30;

    /// <summary>NFR-12: hạn mức request mỗi ngày của gói miễn phí (so lại trên AI Studio khi triển khai); cảnh báo Admin ở 80%.</summary>
    public int ProviderDailyRequestLimit { get; set; } = 1000;

    public int QuotaWarningPercent { get; set; } = 80;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey);
}
