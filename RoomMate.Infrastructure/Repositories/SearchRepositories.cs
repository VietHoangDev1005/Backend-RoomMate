using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Domain.Entities;
using RoomMate.Domain.Enums;
using RoomMate.Infrastructure.DBContext;

namespace RoomMate.Infrastructure.Repositories;

public sealed class RoomSearchRepository(AppDbContext db) : IRoomSearchRepository
{
    /// <summary>BR-20. Room, Property và User đã có query filter xóa mềm.</summary>
    private IQueryable<Room> Searchable() => db.Rooms.Where(r =>
        r.ApprovalStatus == ApprovalStatus.Approved
        && (r.Status == RoomStatus.Available || r.Status == RoomStatus.AvailableSoon)
        && r.Property.Landlord.Status == UserStatus.Active);

    private IQueryable<Room> WithProperty(IQueryable<Room> rooms) =>
        rooms.Include(r => r.Property).ThenInclude(p => p.Ward).Include(r => r.Property).ThenInclude(p => p.Landlord);

    public async Task<(List<Room> Rooms, int Total)> SearchAsync(RoomSearchFilter f, int page, int pageSize, CancellationToken ct)
    {
        var rooms = Filter(Searchable(), f);

        var total = await rooms.CountAsync(ct);
        var now = f.Now;
        var ordered = f.Sort switch
        {
            // BR-21: "gần trường nhất" theo khoảng cách đường chim bay tới cơ sở đang chọn (validator bắt buộc có CampusId).
            "nearest" => rooms.OrderBy(r => r.Property.PropertyCampusTravels.Where(t => t.CampusId == f.CampusId)
                .Select(t => (int?)t.StraightLineMeters).FirstOrDefault()).ThenByDescending(r => r.UpdatedAt),
            "price_asc" => rooms.OrderBy(r => r.MonthlyRent).ThenByDescending(r => r.UpdatedAt),
            "price_desc" => rooms.OrderByDescending(r => r.MonthlyRent).ThenByDescending(r => r.UpdatedAt),
            // BR-21: phòng có từ 3 đánh giá trở lên đứng trước.
            "rating" => rooms.OrderByDescending(r => r.RatingCount >= 3).ThenByDescending(r => r.RatingAverage)
                .ThenByDescending(r => r.RatingCount).ThenByDescending(r => r.UpdatedAt),
            // BR-92: ở sắp xếp mặc định, tin đang đẩy đứng trước, giữa chúng theo thời điểm bắt đầu đẩy gần nhất.
            _ => rooms.OrderByDescending(r => r.BoostEndsAt > now)
                .ThenByDescending(r => r.BoostEndsAt > now ? r.BoostStartedAt : null)
                .ThenByDescending(r => r.UpdatedAt),
        };

        var page_ = await WithProperty(ordered.ThenBy(r => r.Id)).AsNoTracking()
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return (page_, total);
    }

    /// <summary>Mọi bộ lọc tìm kiếm, dùng chung cho danh sách và bản đồ.</summary>
    private static IQueryable<Room> Filter(IQueryable<Room> rooms, RoomSearchFilter f)
    {

        // FR-SRCH-01: từ khóa trong tiêu đề, mô tả, tên dãy, địa chỉ, xã, tỉnh; f_search_vector bỏ dấu cả hai phía.
        if (f.TsQuery is not null)
            rooms = rooms.Where(r => AppDbContext.SearchVector(
                    r.Title + " " + r.Description + " " + r.Property.Name + " " + r.Property.AddressLine + " "
                    + r.Property.Ward.Name + " " + r.Property.Ward.ProvinceName)
                .Matches(EF.Functions.ToTsQuery("simple", AppDbContext.Unaccent(f.TsQuery))));

        if (f.ProvinceCode is not null) rooms = rooms.Where(r => r.Property.Ward.ProvinceCode == f.ProvinceCode);
        if (f.WardId is not null) rooms = rooms.Where(r => r.Property.WardId == f.WardId);
        if (f.MinRent is not null) rooms = rooms.Where(r => r.MonthlyRent >= f.MinRent);
        if (f.MaxRent is not null) rooms = rooms.Where(r => r.MonthlyRent <= f.MaxRent);
        if (f.MinArea is not null) rooms = rooms.Where(r => r.AreaM2 >= f.MinArea);
        if (f.MaxArea is not null) rooms = rooms.Where(r => r.AreaM2 <= f.MaxArea);
        if (f.RoomTypes.Count > 0) rooms = rooms.Where(r => f.RoomTypes.Contains(r.RoomType));
        foreach (var amenityId in f.AmenityIds) rooms = rooms.Where(r => r.AmenityIds.Contains(amenityId));
        if (f.Occupants is not null) rooms = rooms.Where(r => r.MaxOccupants >= f.Occupants);
        if (f.Gender is not null) rooms = rooms.Where(r => r.GenderRestriction == GenderRestriction.Any || r.GenderRestriction == f.Gender);
        if (f.NoCurfew) rooms = rooms.Where(r => r.Property.CurfewTime == null);
        if (f.NotSharedWithLandlord) rooms = rooms.Where(r => !r.Property.SharedWithLandlord);
        if (f.AllowPets) rooms = rooms.Where(r => r.Property.AllowPets);

        // FR-SRCH-03: theo cơ sở trường. Chỉ dãy trọ trong 10 km mới có dòng property_campus_travel (BR-22); thời gian đi null
        // (chưa tính hoặc ORS lỗi) thì dãy trọ bị bỏ qua khi lọc theo thời gian (BR-24).
        if (f.CampusId is { } campusId)
        {
            rooms = f.TravelMode switch
            {
                "walk" => rooms.Where(r => r.Property.PropertyCampusTravels.Any(t => t.CampusId == campusId && t.WalkSeconds <= f.MaxSeconds)),
                "bike" => rooms.Where(r => r.Property.PropertyCampusTravels.Any(t => t.CampusId == campusId && t.BikeSeconds <= f.MaxSeconds)),
                "motorbike" => rooms.Where(r => r.Property.PropertyCampusTravels.Any(t => t.CampusId == campusId && t.MotorbikeSeconds <= f.MaxSeconds)),
                _ => rooms.Where(r => r.Property.PropertyCampusTravels.Any(t => t.CampusId == campusId
                    && (f.MaxMeters == null || t.StraightLineMeters <= f.MaxMeters))),
            };
        }

        // FR-SRCH-06: "Tìm trong khu vực này" theo khung bản đồ hiện tại.
        if (f.Bounds is { } b)
        {
            var area = new Polygon(new LinearRing([
                new Coordinate(b.West, b.South), new Coordinate(b.East, b.South), new Coordinate(b.East, b.North),
                new Coordinate(b.West, b.North), new Coordinate(b.West, b.South)])) { SRID = 4326 };
            rooms = rooms.Where(r => r.Property.Location.Intersects(area));
        }

        return rooms;
    }

    public async Task<List<MapPin>> GetMapPinsAsync(RoomSearchFilter f, int limit, CancellationToken ct)
    {
        var now = f.Now;
        var pins = await Filter(Searchable(), f)
            .GroupBy(r => new { r.PropertyId, r.Property.Name, r.Property.Location })
            .Select(g => new
            {
                g.Key.PropertyId, g.Key.Name, g.Key.Location,
                MinRent = g.Min(r => r.MonthlyRent), Count = g.Count(), Featured = g.Any(r => r.BoostEndsAt > now),
            })
            .OrderBy(x => x.MinRent).ThenBy(x => x.PropertyId)
            .Take(limit)
            .ToListAsync(ct);
        return pins.Select(x => new MapPin(x.PropertyId, x.Name, x.Location.Y, x.Location.X, x.MinRent, x.Count, x.Featured)).ToList();
    }

    public Task<Dictionary<Guid, PropertyCampusTravel>> GetTravelToCampusAsync(IEnumerable<Guid> propertyIds, Guid campusId, CancellationToken ct)
    {
        var ids = propertyIds.Distinct().ToList();
        return db.PropertyCampusTravels.AsNoTracking().Include(t => t.Campus)
            .Where(t => t.CampusId == campusId && ids.Contains(t.PropertyId))
            .ToDictionaryAsync(t => t.PropertyId, ct);
    }

    public Task<Room?> GetOpenableRoomAsync(Guid id, CancellationToken ct) =>
        WithProperty(db.Rooms).AsNoTracking().FirstOrDefaultAsync(r => r.Id == id
            && r.ApprovalStatus == ApprovalStatus.Approved && r.Status != RoomStatus.Hidden
            && r.Property.Landlord.Status == UserStatus.Active, ct);

    public async Task<(int ActiveListings, decimal RatingAverage, int RatingCount)> GetLandlordStatsAsync(Guid landlordId, CancellationToken ct)
    {
        var mine = db.Rooms.Where(r => r.Property.LandlordId == landlordId);
        var active = await Searchable().CountAsync(r => r.Property.LandlordId == landlordId, ct);
        var ratings = await mine.Where(r => r.RatingCount > 0)
            .GroupBy(_ => 1)
            .Select(g => new { Count = g.Sum(r => r.RatingCount), Weighted = g.Sum(r => r.RatingAverage * r.RatingCount) })
            .FirstOrDefaultAsync(ct);
        return ratings is null || ratings.Count == 0
            ? (active, 0m, 0)
            : (active, Math.Round(ratings.Weighted / ratings.Count, 1), ratings.Count);
    }

    public Task<List<PropertyCampusTravel>> GetTravelTimesAsync(Guid propertyId, CancellationToken ct) =>
        db.PropertyCampusTravels.AsNoTracking().Include(t => t.Campus)
            .Where(t => t.PropertyId == propertyId && !t.Campus.IsHidden)
            .OrderBy(t => t.StraightLineMeters)
            .ToListAsync(ct);

    public Task RecordViewAsync(Guid roomId, string viewerKey, DateTime now, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"""
            INSERT INTO room_events (room_id, viewer_key, event_type, created_at)
            SELECT {roomId}, {viewerKey}, 'View', {now}
            WHERE NOT EXISTS (
                SELECT 1 FROM room_events
                WHERE room_id = {roomId} AND viewer_key = {viewerKey} AND event_type = 'View' AND created_at > {now.AddHours(-24)})
            """, ct);

    public void AddEvent(RoomEvent roomEvent) => db.RoomEvents.Add(roomEvent);

    public Task<bool> IsFavoriteAsync(Guid userId, Guid roomId, CancellationToken ct) =>
        db.Favorites.AnyAsync(f => f.UserId == userId && f.RoomId == roomId, ct);

    public Task<int> CountFavoritesAsync(Guid userId, CancellationToken ct) => db.Favorites.CountAsync(f => f.UserId == userId, ct);

    public void AddFavorite(Favorite favorite) => db.Favorites.Add(favorite);

    public Task RemoveFavoriteAsync(Guid userId, Guid roomId, CancellationToken ct) =>
        db.Favorites.Where(f => f.UserId == userId && f.RoomId == roomId).ExecuteDeleteAsync(ct);

    public async Task<List<(Room Room, DateTime At)>> GetFavoritesAsync(Guid userId, CancellationToken ct) =>
        (await db.Favorites.IgnoreQueryFilters().AsNoTracking()
            .Where(f => f.UserId == userId)
            .OrderByDescending(f => f.CreatedAt)
            .Select(f => new { f.Room, f.Room.Property, f.Room.Property.Ward, f.Room.Property.Landlord, f.CreatedAt })
            .ToListAsync(ct))
        .Select(x => (Attach(x.Room, x.Property, x.Ward, x.Landlord), x.CreatedAt)).ToList();

    public async Task<List<(Room Room, DateTime At)>> GetViewedAsync(string viewerKey, int limit, CancellationToken ct)
    {
        var latest = await db.RoomEvents.AsNoTracking()
            .Where(e => e.ViewerKey == viewerKey && e.EventType == RoomEventType.View)
            .GroupBy(e => e.RoomId)
            .Select(g => new { RoomId = g.Key, At = g.Max(e => e.CreatedAt) })
            .OrderByDescending(x => x.At)
            .Take(limit)
            .ToListAsync(ct);
        var ids = latest.Select(x => x.RoomId).ToList();
        var rooms = (await db.Rooms.IgnoreQueryFilters().AsNoTracking()
                .Where(r => ids.Contains(r.Id))
                .Select(r => new { Room = r, r.Property, r.Property.Ward, r.Property.Landlord })
                .ToListAsync(ct))
            .ToDictionary(x => x.Room.Id, x => Attach(x.Room, x.Property, x.Ward, x.Landlord));
        return latest.Where(x => rooms.ContainsKey(x.RoomId)).Select(x => (rooms[x.RoomId], x.At)).ToList();
    }

    private static Room Attach(Room room, Property property, Ward ward, User landlord)
    {
        property.Ward = ward;
        property.Landlord = landlord;
        room.Property = property;
        return room;
    }
}
