using Microsoft.EntityFrameworkCore;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Domain.DTO.ResponseModel;
using RoomMate.Domain.Entities;
using RoomMate.Domain.Enums;
using RoomMate.Infrastructure.DBContext;

namespace RoomMate.Infrastructure.Repositories;

public sealed class CatalogRepository(AppDbContext db) : ICatalogRepository
{
    public Task<List<ProvinceResponse>> GetProvincesAsync(CancellationToken ct) =>
        db.Wards.AsNoTracking()
            .Where(w => w.RetiredAt == null)
            .GroupBy(w => new { w.ProvinceCode, w.ProvinceName, w.ProvinceKind })
            .OrderBy(g => g.Key.ProvinceName)
            .Select(g => new ProvinceResponse(g.Key.ProvinceCode, g.Key.ProvinceName, g.Key.ProvinceKind))
            .ToListAsync(ct);

    public Task<List<WardResponse>> GetWardsAsync(string provinceCode, CancellationToken ct) =>
        db.Wards.AsNoTracking()
            .Where(w => w.ProvinceCode == provinceCode && w.RetiredAt == null)
            .OrderBy(w => w.Name)
            .Select(w => new WardResponse(w.Id, w.Code, w.Name, w.Kind))
            .ToListAsync(ct);

    public Task<Ward?> GetWardAsync(int id, CancellationToken ct) => db.Wards.FirstOrDefaultAsync(w => w.Id == id, ct);

    public Task<List<Ward>> GetAllWardsForSyncAsync(CancellationToken ct) => db.Wards.ToListAsync(ct);

    public void AddWard(Ward ward) => db.Wards.Add(ward);

    public Task<List<Amenity>> GetAllAmenitiesAsync(CancellationToken ct) =>
        db.Amenities.AsNoTracking().OrderBy(a => a.SortOrder).ThenBy(a => a.Id).ToListAsync(ct);

    public Task<Amenity?> GetAmenityAsync(int id, CancellationToken ct) => db.Amenities.FirstOrDefaultAsync(a => a.Id == id, ct);

    public void AddAmenity(Amenity amenity) => db.Amenities.Add(amenity);

    public Task<List<Ward>> GetActiveWardsByCodeAsync(IEnumerable<string> codes, CancellationToken ct)
    {
        var list = codes.Distinct().ToList();
        return db.Wards.Where(w => list.Contains(w.Code) && w.RetiredAt == null).ToListAsync(ct);
    }

    public Task<List<Amenity>> GetVisibleAmenitiesAsync(CancellationToken ct) =>
        db.Amenities.AsNoTracking().Where(a => !a.IsHidden).OrderBy(a => a.SortOrder).ThenBy(a => a.Id).ToListAsync(ct);
}

public sealed class ListingRepository(AppDbContext db) : IListingRepository
{
    public void AddProperty(Property property) => db.Properties.Add(property);

    public void AddRoom(Room room) => db.Rooms.Add(room);

    public Task<Property?> GetPropertyAsync(Guid id, Guid landlordId, CancellationToken ct) =>
        db.Properties.Include(p => p.Ward).FirstOrDefaultAsync(p => p.Id == id && p.LandlordId == landlordId, ct);

    public async Task<List<(Property Property, int RoomCount)>> GetPropertiesAsync(Guid landlordId, CancellationToken ct) =>
        (await db.Properties.AsNoTracking()
            .Where(p => p.LandlordId == landlordId)
            .OrderByDescending(p => p.CreatedAt)
            .Select(p => new { Property = p, p.Ward, RoomCount = p.Rooms.Count() })
            .ToListAsync(ct))
        .Select(x => { x.Property.Ward = x.Ward; return (x.Property, x.RoomCount); })
        .ToList();

    public Task<int> CountRoomsAsync(Guid propertyId, CancellationToken ct) => db.Rooms.CountAsync(r => r.PropertyId == propertyId, ct);

    // Khớp unique index ux_rooms_property_room_code (property_id, lower(room_code)); phòng đã xóa bị query filter bỏ qua.
    public Task<bool> RoomCodeTakenAsync(Guid propertyId, string roomCode, Guid? exceptRoomId, CancellationToken ct)
    {
        var code = roomCode.ToLower();
        return db.Rooms.AnyAsync(r => r.PropertyId == propertyId && r.RoomCode != null && r.RoomCode.ToLower() == code
            && (exceptRoomId == null || r.Id != exceptRoomId), ct);
    }

    public Task<Room?> GetRoomAsync(Guid id, Guid landlordId, CancellationToken ct) =>
        db.Rooms.Include(r => r.Property).FirstOrDefaultAsync(r => r.Id == id && r.Property.LandlordId == landlordId, ct);

    public Task<List<Room>> GetRoomsAsync(Guid landlordId, Guid? propertyId, string? approvalStatus, string? status, CancellationToken ct)
    {
        var query = db.Rooms.AsNoTracking().Include(r => r.Property).Where(r => r.Property.LandlordId == landlordId);
        if (propertyId is not null) query = query.Where(r => r.PropertyId == propertyId);
        if (approvalStatus is not null) query = query.Where(r => r.ApprovalStatus == approvalStatus);
        if (status is not null) query = query.Where(r => r.Status == status);
        return query.OrderByDescending(r => r.UpdatedAt).ToListAsync(ct);
    }

    public async Task<(List<Room> Rooms, int Total)> GetPendingRoomsAsync(int page, int pageSize, CancellationToken ct)
    {
        var pending = db.Rooms.Where(r => r.ApprovalStatus == ApprovalStatus.PendingReview);
        var total = await pending.CountAsync(ct);
        var rooms = await pending.AsNoTracking()
            .Include(r => r.Property).ThenInclude(p => p.Ward)
            .Include(r => r.Property).ThenInclude(p => p.Landlord)
            .OrderBy(r => r.SubmittedAt).ThenBy(r => r.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync(ct);
        return (rooms, total);
    }

    public Task<Room?> GetRoomForReviewAsync(Guid id, CancellationToken ct) =>
        db.Rooms
            .Include(r => r.Property).ThenInclude(p => p.Ward)
            .Include(r => r.Property).ThenInclude(p => p.Landlord)
            .FirstOrDefaultAsync(r => r.Id == id, ct);

    public Task<bool> RoomHasActiveTenancyAsync(Guid roomId, CancellationToken ct) =>
        db.Tenancies.AnyAsync(t => t.RoomId == roomId && t.Status == TenancyStatus.Active, ct);

    public async Task<RoomStatsResponse> GetRoomStatsAsync(Guid roomId, DateTime now, CancellationToken ct)
    {
        DateTime from7 = now.AddDays(-7), from30 = now.AddDays(-30);
        // Một lần gọi database; room_events chỉ giữ 30 ngày nên cửa sổ 30 ngày vẫn đủ dữ liệu.
        var row = (await db.Database.SqlQuery<RoomStatsRow>($$"""
            SELECT
                count(*) FILTER (WHERE e.event_type = 'View' AND e.created_at > {{from7}})        AS "Views7",
                count(*) FILTER (WHERE e.event_type = 'View')                                     AS "Views30",
                count(*) FILTER (WHERE e.event_type = 'PhoneReveal' AND e.created_at > {{from7}}) AS "Reveals7",
                count(*) FILTER (WHERE e.event_type = 'PhoneReveal')                              AS "Reveals30",
                (SELECT count(*) FROM favorites f JOIN users u ON u.id = f.user_id AND u.deleted_at IS NULL
                 WHERE f.room_id = {{roomId}} AND f.created_at > {{from7}} AND f.created_at <= {{now}})  AS "Saves7",
                (SELECT count(*) FROM favorites f JOIN users u ON u.id = f.user_id AND u.deleted_at IS NULL
                 WHERE f.room_id = {{roomId}} AND f.created_at > {{from30}} AND f.created_at <= {{now}}) AS "Saves30",
                (SELECT count(*) FROM favorites f JOIN users u ON u.id = f.user_id AND u.deleted_at IS NULL
                 WHERE f.room_id = {{roomId}})                                                          AS "SavesTotal",
                (SELECT count(*) FROM conversations c WHERE c.room_id = {{roomId}} AND c.type = 'RoomInquiry'
                 AND c.created_at > {{from7}} AND c.created_at <= {{now}})                               AS "Chats7",
                (SELECT count(*) FROM conversations c WHERE c.room_id = {{roomId}} AND c.type = 'RoomInquiry'
                 AND c.created_at > {{from30}} AND c.created_at <= {{now}})                              AS "Chats30",
                (SELECT count(*) FROM appointments a WHERE a.room_id = {{roomId}}
                 AND a.created_at > {{from7}} AND a.created_at <= {{now}})                               AS "Appointments7",
                (SELECT count(*) FROM appointments a WHERE a.room_id = {{roomId}}
                 AND a.created_at > {{from30}} AND a.created_at <= {{now}})                              AS "Appointments30"
            FROM room_events e
            WHERE e.room_id = {{roomId}} AND e.created_at > {{from30}} AND e.created_at <= {{now}}
            """).ToListAsync(ct)).Single();

        return new RoomStatsResponse(roomId, now,
            new RoomStatsPeriod((int)row.Views7, (int)row.Reveals7, (int)row.Saves7, (int)row.Chats7, (int)row.Appointments7),
            new RoomStatsPeriod((int)row.Views30, (int)row.Reveals30, (int)row.Saves30, (int)row.Chats30, (int)row.Appointments30),
            (int)row.SavesTotal);
    }

    private sealed class RoomStatsRow
    {
        public long Views7 { get; set; }
        public long Views30 { get; set; }
        public long Reveals7 { get; set; }
        public long Reveals30 { get; set; }
        public long Saves7 { get; set; }
        public long Saves30 { get; set; }
        public long SavesTotal { get; set; }
        public long Chats7 { get; set; }
        public long Chats30 { get; set; }
        public long Appointments7 { get; set; }
        public long Appointments30 { get; set; }
    }

    public Task<bool> PropertyHasActiveTenancyAsync(Guid propertyId, CancellationToken ct) =>
        db.Tenancies.AnyAsync(t => t.Status == TenancyStatus.Active && t.Room != null && t.Room.PropertyId == propertyId, ct);

    public Task ResubmitApprovedRoomsAsync(Guid propertyId, DateTime now, CancellationToken ct) =>
        db.Rooms.Where(r => r.PropertyId == propertyId && r.ApprovalStatus == ApprovalStatus.Approved).ExecuteUpdateAsync(s => s
            .SetProperty(r => r.ApprovalStatus, ApprovalStatus.PendingReview)
            .SetProperty(r => r.SubmittedAt, now), ct);

    public Task ClearTravelTimesAsync(Guid propertyId, CancellationToken ct) =>
        db.PropertyCampusTravels.Where(t => t.PropertyId == propertyId).ExecuteDeleteAsync(ct);

    public Task SoftDeleteRoomsAsync(Guid propertyId, DateTime now, CancellationToken ct) =>
        db.Rooms.Where(r => r.PropertyId == propertyId).ExecuteUpdateAsync(s => s.SetProperty(r => r.DeletedAt, now), ct);

    public Task<int> PromoteAvailableSoonAsync(DateOnly today, CancellationToken ct) =>
        db.Rooms.Where(r => r.Status == RoomStatus.AvailableSoon && r.AvailableFrom <= today).ExecuteUpdateAsync(s => s
            .SetProperty(r => r.Status, RoomStatus.Available)
            .SetProperty(r => r.AvailableFrom, (DateOnly?)null), ct);

    public Task<int> HideStaleRoomsAsync(DateTime cutoff, CancellationToken ct) =>
        db.Rooms.Where(r => r.ApprovalStatus == ApprovalStatus.Approved
                && (r.Status == RoomStatus.Available || r.Status == RoomStatus.AvailableSoon)
                && r.LastConfirmedAt < cutoff)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, RoomStatus.Hidden), ct);
}
