namespace RoomMate.Domain.Settings;

/// <summary>
/// OpenRouteService Matrix API tính thời gian đi tới cơ sở trường (BR-22, BR-24). Mục "OpenRouteService" trong appsettings.
/// ApiKey là bí mật (openrouteservice.org → Dashboard → Tokens, gói Standard miễn phí): chỉ để trong appsettings.Development.json
/// hoặc biến môi trường OpenRouteService__ApiKey. Thiếu key thì chỉ có khoảng cách đường chim bay.
/// </summary>
public class OpenRouteServiceSettings
{
    public string ApiKey { get; set; } = "";

    public string BaseUrl { get; set; } = "https://api.openrouteservice.org/";

    public int TimeoutSeconds { get; set; } = 15;

    /// <summary>NFR-12: hạn mức request Matrix mỗi ngày của gói miễn phí (so lại trên dashboard ORS khi triển khai).</summary>
    public int DailyRequestLimit { get; set; } = 500;

    /// <summary>Số dãy trọ tính mỗi lượt job (mỗi dãy 3 request: đi bộ, xe đạp, xe máy).</summary>
    public int BatchSize { get; set; } = 20;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey);
}
