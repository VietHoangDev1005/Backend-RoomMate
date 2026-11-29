using RoomMate.Domain.Entities;

namespace RoomMate.Application.RepositoryInterfaces;

/// <summary>Một dãy trọ chờ tính thời gian đi cùng các cơ sở trường trong 10 km của nó.</summary>
public record PendingTravel(Guid PropertyId, double Latitude, double Longitude, List<(Guid CampusId, double Latitude, double Longitude)> Campuses);

/// <summary>
/// Bảng property_campus_travel (BR-22, BR-23, BR-24). Dãy trọ có properties.travel_times_computed_at = null là "chờ tính thời gian đi".
/// </summary>
public interface ITravelTimeRepository
{
    public const int MaxStraightLineMeters = 10_000;

    /// <summary>
    /// Ghi khoảng cách đường chim bay (PostGIS) tới mọi cơ sở trường chưa ẩn trong 10 km. Lọc theo một dãy trọ, một cơ sở trường,
    /// hoặc (cả hai null) mọi dãy trọ đang chờ tính. Trả về số dòng đã ghi.
    /// </summary>
    Task<int> RefreshStraightLinesAsync(Guid? propertyId, Guid? campusId, CancellationToken ct);

    /// <summary>BR-23: cơ sở trường mới hoặc dời vị trí: xóa dòng cũ của nó và đánh dấu các dãy trọ trong 10 km quanh vị trí mới chờ tính lại.</summary>
    Task ResetCampusAsync(Guid campusId, CancellationToken ct);

    Task<List<PendingTravel>> GetPendingAsync(int limit, CancellationToken ct);

    /// <summary>Ghi thời gian đi theo từng phương tiện và đánh dấu dãy trọ đã tính xong.</summary>
    Task SaveTimesAsync(Guid propertyId, IReadOnlyDictionary<Guid, (int? Road, int? Walk, int? Bike, int? Motorbike)> times, DateTime now, CancellationToken ct);

    /// <summary>NFR-12: số request OpenRouteService từ <paramref name="since"/>.</summary>
    Task<int> CountRequestsSinceAsync(DateTime since, CancellationToken ct);

    void AddLog(ExternalLog log);
}
