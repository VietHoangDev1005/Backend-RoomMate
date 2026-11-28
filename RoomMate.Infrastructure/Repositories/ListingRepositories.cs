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
