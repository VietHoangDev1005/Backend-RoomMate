namespace RoomMate.Domain.Settings;

/// <summary>
/// OpenRouteService Matrix API tính thời gian đi tới cơ sở trường (BR-22, BR-24). Mục "OpenRouteService" trong appsettings.
/// ApiKey là bí mật (account.heigit.org → API Key, gói Basic miễn phí): chỉ để trong appsettings.Development.json
/// hoặc biến môi trường OpenRouteService__ApiKey. Thiếu key thì chỉ có khoảng cách đường chim bay.
/// </summary>
public class OpenRouteServiceSettings
{
    public string ApiKey { get; set; } = "";

    /// <summary>
    /// Từ 28/9/2026 HeiGIT tắt api.openrouteservice.org; địa chỉ mới có dạng api.heigit.org/openrouteservice/v2/... (đường dẫn
    /// phía sau giữ nguyên, key cũ dùng được).
    /// </summary>
    public string BaseUrl { get; set; } = "https://api.heigit.org/openrouteservice/";

    public int TimeoutSeconds { get; set; } = 15;

    /// <summary>NFR-12: hạn mức Matrix V2 mỗi ngày của gói Basic miễn phí là 500 (dashboard account.heigit.org, 28/11/2026).</summary>
    public int DailyRequestLimit { get; set; } = 500;

    /// <summary>
    /// Số dãy trọ tính mỗi lượt job. Mỗi dãy 3 request (đi bộ, xe đạp, xe máy) gửi liền nhau, mà gói Basic chỉ cho 40 request
    /// Matrix mỗi phút, nên 13 dãy = 39 request là tối đa an toàn cho một lượt.
    /// </summary>
    public int BatchSize { get; set; } = 13;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey);
}
