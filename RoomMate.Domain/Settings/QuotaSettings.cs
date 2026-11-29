namespace RoomMate.Domain.Settings;

/// <summary>
/// NFR-12: hạn mức miễn phí mỗi ngày của dịch vụ ngoài, hiển thị trên dashboard. Program.cs đọc từ đúng khóa cấu hình của
/// từng dịch vụ (Gemini:ProviderDailyRequestLimit, OpenRouteService:DailyRequestLimit, SmtpSettings:DailySendLimit) nên mỗi
/// con số chỉ khai báo một chỗ.
/// </summary>
public class QuotaSettings
{
    public int Gemini { get; set; } = 1000;

    public int OpenRouteService { get; set; } = 500;

    /// <summary>Gmail cá nhân gửi tối đa khoảng 500 email mỗi ngày.</summary>
    public int Smtp { get; set; } = 500;

    public int WarningPercent { get; set; } = 80;
}
