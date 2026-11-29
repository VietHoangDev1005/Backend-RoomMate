using RoomMate.Domain.Entities;

namespace RoomMate.Application.RepositoryInterfaces;

/// <summary>Vùng bản đồ (độ).</summary>
public record BoundingBox(double South, double West, double North, double East);

/// <summary>
/// Bộ lọc đã kiểm tra. TsQuery: các từ khóa dạng "phong:* &amp; tro:*" (chưa bỏ dấu, database bỏ dấu khi so).
/// CampusId kèm MaxMeters (bán kính đường chim bay) hoặc TravelMode + MaxSeconds (thời gian đi, dãy trọ chưa tính thì bị bỏ qua - BR-24).
/// </summary>
public record RoomSearchFilter(
    string? TsQuery, string? ProvinceCode, int? WardId, long? MinRent, long? MaxRent, decimal? MinArea, decimal? MaxArea,
    List<string> RoomTypes, List<int> AmenityIds, short? Occupants, string? Gender, bool NoCurfew, bool NotSharedWithLandlord,
    bool AllowPets, string Sort, DateTime Now,
    Guid? CampusId = null, int? MaxMeters = null, string? TravelMode = null, int? MaxSeconds = null, BoundingBox? Bounds = null);

/// <summary>Một dãy trọ trên bản đồ (FR-SRCH-06).</summary>
public record MapPin(Guid PropertyId, string PropertyName, double Latitude, double Longitude, long MinRent, int RoomCount, bool HasFeatured);

/// <summary>
/// Tìm phòng và các thao tác của người xem (FR-SRCH, FR-FAV). "Hiển thị công khai" (BR-20): tin Đã duyệt, Còn trống hoặc Sắp trống,
/// chủ trọ không bị khóa, chưa bị xóa. "Mở được trang chi tiết": tin Đã duyệt, không bị chủ trọ Ẩn, chủ trọ không bị khóa.
/// Mọi Room trả về đều kèm Property, Property.Ward, Property.Landlord.
/// </summary>
public interface IRoomSearchRepository
{
    Task<(List<Room> Rooms, int Total)> SearchAsync(RoomSearchFilter filter, int page, int pageSize, CancellationToken ct);

    /// <summary>FR-SRCH-06: các dãy trọ có phòng khớp bộ lọc trong vùng bản đồ, tối đa <paramref name="limit"/> pin.</summary>
    Task<List<MapPin>> GetMapPinsAsync(RoomSearchFilter filter, int limit, CancellationToken ct);

    /// <summary>Khoảng cách, thời gian đi từ các dãy trọ tới một cơ sở trường (để hiện trên thẻ phòng).</summary>
    Task<Dictionary<Guid, PropertyCampusTravel>> GetTravelToCampusAsync(IEnumerable<Guid> propertyIds, Guid campusId, CancellationToken ct);

    Task<Room?> GetOpenableRoomAsync(Guid id, CancellationToken ct);

    /// <summary>Số tin đang hiển thị công khai của chủ trọ và điểm đánh giá trung bình trên các phòng (có trọng số theo số đánh giá).</summary>
    Task<(int ActiveListings, decimal RatingAverage, int RatingCount)> GetLandlordStatsAsync(Guid landlordId, CancellationToken ct);

    /// <summary>Thời gian đi tới các cơ sở trường chưa ẩn, gần nhất trước; có kèm Campus.</summary>
    Task<List<PropertyCampusTravel>> GetTravelTimesAsync(Guid propertyId, CancellationToken ct);

    /// <summary>BR-26: thêm một lượt xem nếu người này chưa có lượt xem phòng này trong 24 giờ qua (nguyên tử trong database).</summary>
    Task RecordViewAsync(Guid roomId, string viewerKey, DateTime now, CancellationToken ct);

    void AddEvent(RoomEvent roomEvent);

    Task<bool> IsFavoriteAsync(Guid userId, Guid roomId, CancellationToken ct);

    Task<int> CountFavoritesAsync(Guid userId, CancellationToken ct);

    void AddFavorite(Favorite favorite);

    Task RemoveFavoriteAsync(Guid userId, Guid roomId, CancellationToken ct);

    /// <summary>Tin đã lưu mới nhất trước, gồm cả tin đã xóa hoặc ngừng hiển thị (BR-37).</summary>
    Task<List<(Room Room, DateTime At)>> GetFavoritesAsync(Guid userId, CancellationToken ct);

    /// <summary>FR-SRCH-10: các phòng xem gần nhất (mỗi phòng một lần, lần xem mới nhất), gồm cả tin đã xóa.</summary>
    Task<List<(Room Room, DateTime At)>> GetViewedAsync(string viewerKey, int limit, CancellationToken ct);
}
