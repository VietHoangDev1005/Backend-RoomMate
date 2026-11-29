namespace RoomMate.Application.ServiceInterfaces;

/// <summary>Profile của OpenRouteService. BR-22: xe máy dùng profile ô tô làm giá trị gần đúng.</summary>
public static class TravelProfile
{
    public const string Walking = "foot-walking";
    public const string Cycling = "cycling-regular";
    public const string Motorbike = "driving-car";
}

public record GeoPoint(double Latitude, double Longitude);

/// <summary>Quãng đường (m) và thời gian (giây) tới từng điểm đến, cùng thứ tự với danh sách gửi đi; null nếu không có đường.</summary>
public record TravelLeg(int? DistanceMeters, int? DurationSeconds);

/// <summary>Nguồn tính thời gian đi (OpenRouteService Matrix API).</summary>
public interface ITravelTimeProvider
{
    bool IsConfigured { get; }

    /// <summary>Một request Matrix: từ một điểm tới nhiều điểm. Ném AppException 503 nếu dịch vụ lỗi hoặc hết hạn mức.</summary>
    Task<List<TravelLeg>> GetLegsAsync(string profile, GeoPoint origin, List<GeoPoint> destinations, CancellationToken ct);
}

public record TravelTimeRunResult(int StraightLineRows, int PropertiesTimed, int Requests, bool PausedUntilTomorrow);

public interface ITravelTimeService
{
    /// <summary>
    /// Một lượt job: cập nhật khoảng cách chim bay cho mọi dãy trọ chờ tính, rồi gọi OpenRouteService cho một lô dãy trọ.
    /// Lỗi hoặc hết hạn mức ngày thì dừng tới 0:00 hôm sau theo giờ Việt Nam (BR-24).
    /// </summary>
    Task<TravelTimeRunResult> RunAsync(CancellationToken ct);
}
