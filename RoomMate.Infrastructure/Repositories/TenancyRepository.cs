using Microsoft.EntityFrameworkCore;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Domain.Entities;
using RoomMate.Domain.Enums;
using RoomMate.Infrastructure.DBContext;

namespace RoomMate.Infrastructure.Repositories;

public sealed class TenancyRepository(AppDbContext db) : ITenancyRepository
{
    // Phòng bị xóa hoặc thành viên xóa tài khoản sau đó: lượt thuê cũ vẫn xem được.
    private IQueryable<Tenancy> WithDetails() => db.Tenancies.IgnoreQueryFilters()
        .Include(t => t.Room).ThenInclude(r => r!.Property).ThenInclude(p => p.Ward)
        .Include(t => t.Landlord)
        .Include(t => t.TenancyMembers).ThenInclude(m => m.User)
        .Include(t => t.Conversation)
        .AsSplitQuery();

    public Task<Room?> GetLandlordRoomAsync(Guid roomId, Guid landlordId, CancellationToken ct) =>
        db.Rooms.Include(r => r.Property).FirstOrDefaultAsync(r => r.Id == roomId && r.Property.LandlordId == landlordId, ct);

    public Task<bool> RoomHasActiveTenancyAsync(Guid roomId, CancellationToken ct) =>
        db.Tenancies.AnyAsync(t => t.RoomId == roomId && t.Status == TenancyStatus.Active, ct);

    public Task<bool> IsActiveMemberAsync(Guid userId, CancellationToken ct) =>
        db.TenancyMembers.AnyAsync(m => m.UserId == userId && m.Status == TenancyMemberStatus.Active, ct);

    public Task<Tenancy?> GetAsync(Guid id, CancellationToken ct) => WithDetails().FirstOrDefaultAsync(t => t.Id == id, ct);

    public Task<Tenancy?> GetByInviteCodeAsync(string code, CancellationToken ct) =>
        WithDetails().FirstOrDefaultAsync(t => t.InviteCode == code, ct);

    public Task<Guid?> GetActiveTenancyIdAsync(Guid userId, CancellationToken ct) =>
        db.TenancyMembers.Where(m => m.UserId == userId && m.Status == TenancyMemberStatus.Active && m.Tenancy.Status == TenancyStatus.Active)
            .Select(m => (Guid?)m.TenancyId).FirstOrDefaultAsync(ct);

    public Task<bool> InviteCodeExistsAsync(string code, CancellationToken ct) => db.Tenancies.AnyAsync(t => t.InviteCode == code, ct);

    public Task<List<TenancyMember>> GetInvitationsAsync(Guid userId, string email, string? phone, DateTime now, CancellationToken ct) =>
        db.TenancyMembers.AsNoTracking().IgnoreQueryFilters()
            .Include(m => m.Tenancy).ThenInclude(t => t.Room).ThenInclude(r => r!.Property).ThenInclude(p => p.Ward)
            .Include(m => m.InvitedBy)
            .Where(m => m.InviteExpiresAt > now && m.Tenancy.Status == TenancyStatus.Active
                && (m.Status == TenancyMemberStatus.Invited || (m.Status == TenancyMemberStatus.Active && m.UserId == null))
                && (m.UserId == userId || m.InviteEmail == email || (phone != null && m.InvitePhone == phone)))
            .OrderByDescending(m => m.CreatedAt)
            .ToListAsync(ct);

    public Task<List<Invoice>> GetRecentInvoicesAsync(Guid tenancyId, int count, CancellationToken ct) =>
        db.Invoices.AsNoTracking().Where(i => i.TenancyId == tenancyId && i.Status != InvoiceStatus.Cancelled)
            .OrderByDescending(i => i.Period).Take(count).ToListAsync(ct);

    public Task<List<Tenancy>> GetLandlordActiveAsync(Guid landlordId, Guid? propertyId, CancellationToken ct) =>
        db.Tenancies.AsNoTracking().IgnoreQueryFilters()
            .Include(t => t.Room).ThenInclude(r => r!.Property)
            .Include(t => t.TenancyMembers).ThenInclude(m => m.User)
            .Where(t => t.LandlordId == landlordId && t.Status == TenancyStatus.Active && (propertyId == null || t.Room!.PropertyId == propertyId))
            .AsSplitQuery()
            .ToListAsync(ct);

    public async Task<Dictionary<Guid, Invoice>> GetLatestInvoicesAsync(List<Guid> tenancyIds, CancellationToken ct)
    {
        var invoices = await db.Invoices.AsNoTracking()
            .Where(i => tenancyIds.Contains(i.TenancyId) && i.Status != InvoiceStatus.Cancelled)
            .GroupBy(i => i.TenancyId)
            .Select(g => g.OrderByDescending(i => i.Period).First())
            .ToListAsync(ct);
        return invoices.ToDictionary(i => i.TenancyId);
    }

    public void Add(Tenancy tenancy) => db.Tenancies.Add(tenancy);

    public void AddMember(TenancyMember member) => db.TenancyMembers.Add(member);

    public void RemoveMember(TenancyMember member) => db.TenancyMembers.Remove(member);

    public void AddReading(MeterReading reading) => db.MeterReadings.Add(reading);
}
