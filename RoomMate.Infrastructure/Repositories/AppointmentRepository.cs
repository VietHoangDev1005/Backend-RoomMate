using Microsoft.EntityFrameworkCore;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Domain.Entities;
using RoomMate.Domain.Enums;
using RoomMate.Infrastructure.DBContext;

namespace RoomMate.Infrastructure.Repositories;

public sealed class AppointmentRepository(AppDbContext db) : IAppointmentRepository
{
    /// <summary>BR-33: lịch Đã xác nhận chuyển Đã diễn ra sau giờ hẹn 2 giờ.</summary>
    public static readonly TimeSpan CompleteAfter = TimeSpan.FromHours(2);

    // Phòng hoặc dãy trọ có thể đã bị xóa mềm sau khi đặt lịch; lịch cũ vẫn phải đọc được.
    private IQueryable<Appointment> WithDetails() => db.Appointments.IgnoreQueryFilters()
        .Include(a => a.Room).ThenInclude(r => r.Property).ThenInclude(p => p.Ward)
        .Include(a => a.Tenant)
        .Include(a => a.Landlord);

    public void Add(Appointment appointment) => db.Appointments.Add(appointment);

    public Task<Appointment?> GetAsync(Guid id, CancellationToken ct) => WithDetails().FirstOrDefaultAsync(a => a.Id == id, ct);

    public Task<Room?> GetBookableRoomAsync(Guid roomId, CancellationToken ct) =>
        db.Rooms.Include(r => r.Property).FirstOrDefaultAsync(r => r.Id == roomId
            && r.ApprovalStatus == ApprovalStatus.Approved
            && (r.Status == RoomStatus.Available || r.Status == RoomStatus.AvailableSoon)
            && r.Property.Landlord.Status == UserStatus.Active, ct);

    public Task<bool> HasActiveForRoomAsync(Guid tenantId, Guid roomId, CancellationToken ct) =>
        db.Appointments.AnyAsync(a => a.TenantId == tenantId && a.RoomId == roomId
            && (a.Status == AppointmentStatus.Pending || a.Status == AppointmentStatus.Confirmed), ct);

    public Task<int> CountPendingAsync(Guid tenantId, CancellationToken ct) =>
        db.Appointments.CountAsync(a => a.TenantId == tenantId && a.Status == AppointmentStatus.Pending, ct);

    public Task<List<Appointment>> GetForTenantAsync(Guid tenantId, string? status, CancellationToken ct) =>
        WithDetails().AsNoTracking()
            .Where(a => a.TenantId == tenantId && (status == null || a.Status == status))
            .OrderByDescending(a => a.ScheduledAt)
            .ToListAsync(ct);

    public Task<List<Appointment>> GetForLandlordAsync(Guid landlordId, string? status, DateTime? from, DateTime? to, CancellationToken ct) =>
        WithDetails().AsNoTracking()
            .Where(a => a.LandlordId == landlordId && (status == null || a.Status == status)
                && (from == null || a.ScheduledAt >= from) && (to == null || a.ScheduledAt < to))
            .OrderBy(a => a.ScheduledAt)
            .ToListAsync(ct);

    public Task<int> ExpirePendingAsync(DateTime now, CancellationToken ct) =>
        db.Appointments.Where(a => a.Status == AppointmentStatus.Pending && a.ScheduledAt <= now)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, AppointmentStatus.Expired), ct);

    public Task<int> CompleteConfirmedAsync(DateTime now, CancellationToken ct)
    {
        var cutoff = now - CompleteAfter;
        return db.Appointments.Where(a => a.Status == AppointmentStatus.Confirmed && a.ScheduledAt <= cutoff)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, AppointmentStatus.Completed), ct);
    }
}
