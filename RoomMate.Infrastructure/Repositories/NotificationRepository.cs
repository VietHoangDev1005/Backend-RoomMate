using Microsoft.EntityFrameworkCore;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Domain.Entities;
using RoomMate.Domain.Enums;
using RoomMate.Infrastructure.DBContext;

namespace RoomMate.Infrastructure.Repositories;

public sealed class NotificationRepository(AppDbContext db) : INotificationRepository
{
    public void Add(Notification notification) => db.Notifications.Add(notification);

    public Task<List<Notification>> GetPageAsync(Guid userId, Guid? before, int limit, CancellationToken ct) =>
        db.Notifications.AsNoTracking()
            // uuidv7 tăng theo thời gian tạo nên so sánh id là phân trang theo thời gian, không bỏ sót khi có thông báo mới.
            .Where(n => n.UserId == userId && (before == null || n.Id.CompareTo(before.Value) < 0))
            .OrderByDescending(n => n.Id)
            .Take(limit)
            .ToListAsync(ct);

    public Task<int> CountUnreadAsync(Guid userId, CancellationToken ct) =>
        db.Notifications.CountAsync(n => n.UserId == userId && n.ReadAt == null, ct);

    public async Task<bool> MarkReadAsync(Guid userId, Guid notificationId, DateTime now, CancellationToken ct) =>
        await db.Notifications.Where(n => n.Id == notificationId && n.UserId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, n => n.ReadAt ?? now), ct) > 0;

    public Task MarkAllReadAsync(Guid userId, DateTime now, CancellationToken ct) =>
        db.Notifications.Where(n => n.UserId == userId && n.ReadAt == null).ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, now), ct);

    public Task<int> DeleteOlderThanAsync(DateTime cutoff, CancellationToken ct) =>
        db.Notifications.Where(n => n.CreatedAt < cutoff).ExecuteDeleteAsync(ct);

    public Task<List<string>> GetPushTokensAsync(Guid userId, DateTime now, CancellationToken ct) =>
        db.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAt == null && t.ExpiresAt > now && t.FcmToken != null)
            .Select(t => t.FcmToken!).Distinct().ToListAsync(ct);

    public async Task<bool> SetPushTokenAsync(Guid userId, string refreshTokenHash, string fcmToken, string platform, DateTime now, CancellationToken ct)
    {
        var updated = await db.RefreshTokens
            .Where(t => t.UserId == userId && t.TokenHash == refreshTokenHash && t.RevokedAt == null && t.ExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.FcmToken, fcmToken).SetProperty(t => t.Platform, platform), ct);
        if (updated == 0) return false;
        await db.RefreshTokens.Where(t => t.FcmToken == fcmToken && t.TokenHash != refreshTokenHash)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.FcmToken, (string?)null), ct);
        return true;
    }

    public Task RemovePushTokenAsync(Guid userId, string refreshTokenHash, CancellationToken ct) =>
        db.RefreshTokens.Where(t => t.UserId == userId && t.TokenHash == refreshTokenHash)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.FcmToken, (string?)null), ct);

    public Task ClearPushTokensAsync(IEnumerable<string> fcmTokens, CancellationToken ct)
    {
        var list = fcmTokens.ToList();
        return db.RefreshTokens.Where(t => t.FcmToken != null && list.Contains(t.FcmToken))
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.FcmToken, (string?)null), ct);
    }

    public async Task<List<DueAppointmentReminder>> GetDueAppointmentRemindersAsync(DateTime now, TimeSpan window, CancellationToken ct)
    {
        var until = now + window;
        // Đã nhắc = người thuê đã có thông báo AppointmentReminder mang appointmentId này.
        var ids = await db.Database.SqlQuery<Guid>($"""
            SELECT a.id AS "Value" FROM appointments a
            WHERE a.status = 'Confirmed' AND a.scheduled_at > {now} AND a.scheduled_at <= {until}
              AND NOT EXISTS (SELECT 1 FROM notifications n
                              WHERE n.user_id = a.tenant_id AND n.type = {NotificationType.AppointmentReminder}
                                AND n.data ->> 'appointmentId' = a.id::text)
            """).ToListAsync(ct);
        return await db.Appointments.IgnoreQueryFilters().Where(a => ids.Contains(a.Id))
            .Select(a => new DueAppointmentReminder(a.Id, a.RoomId, a.TenantId, a.LandlordId, a.Room.Title, a.ScheduledAt))
            .ToListAsync(ct);
    }

    public async Task<List<DueListingReminder>> GetDueListingRemindersAsync(DateTime cutoff, CancellationToken ct)
    {
        // Đã nhắc = chủ trọ có thông báo ConfirmAvailableReminder cho phòng này sau lần xác nhận cuối.
        var ids = await db.Database.SqlQuery<Guid>($"""
            SELECT r.id AS "Value" FROM rooms r
            WHERE r.deleted_at IS NULL AND r.approval_status = 'Approved' AND r.status IN ('Available', 'AvailableSoon')
              AND r.last_confirmed_at < {cutoff}
              AND NOT EXISTS (SELECT 1 FROM notifications n
                              WHERE n.type = {NotificationType.ConfirmAvailableReminder}
                                AND n.data ->> 'roomId' = r.id::text AND n.created_at > r.last_confirmed_at)
            """).ToListAsync(ct);
        return await db.Rooms.Where(r => ids.Contains(r.Id))
            .Select(r => new DueListingReminder(r.Id, r.Property.LandlordId, r.Title))
            .ToListAsync(ct);
    }
}
