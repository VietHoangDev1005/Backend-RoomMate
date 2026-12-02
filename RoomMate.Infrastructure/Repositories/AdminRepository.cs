using Microsoft.EntityFrameworkCore;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Domain.Entities;
using RoomMate.Domain.Enums;
using RoomMate.Infrastructure.DBContext;

namespace RoomMate.Infrastructure.Repositories;

public sealed class AdminRepository(AppDbContext db) : IAdminRepository
{
    public Task<Dictionary<string, int>> CountUsersByRoleAsync(CancellationToken ct) =>
        db.Users.Where(u => u.IsVerified).GroupBy(u => u.Role).ToDictionaryAsync(g => g.Key, g => g.Count(), ct);

    public Task<int> CountUsersCreatedSinceAsync(DateTime since, CancellationToken ct) =>
        db.Users.CountAsync(u => u.IsVerified && u.CreatedAt >= since, ct);

    public Task<Dictionary<string, int>> CountRoomsByApprovalAsync(CancellationToken ct) =>
        db.Rooms.GroupBy(r => r.ApprovalStatus).ToDictionaryAsync(g => g.Key, g => g.Count(), ct);

    public Task<Dictionary<string, int>> CountRoomsByStatusAsync(CancellationToken ct) =>
        db.Rooms.GroupBy(r => r.Status).ToDictionaryAsync(g => g.Key, g => g.Count(), ct);

    public async Task<(int Reports, int Targets)> CountOpenReportsAsync(CancellationToken ct)
    {
        var open = db.Reports.Where(r => r.Status == ReportStatus.Open);
        return (await open.CountAsync(ct), await open.Select(r => new { r.TargetType, r.TargetId }).Distinct().CountAsync(ct));
    }

    public Task<Dictionary<string, int>> CountExternalCallsSinceAsync(DateTime since, CancellationToken ct) =>
        db.ExternalLogs.Where(l => l.CreatedAt >= since && (l.CountedTowardQuota || !l.Success))
            .GroupBy(l => l.Provider).ToDictionaryAsync(g => g.Key, g => g.Count(), ct);

    public async Task<(List<User> Users, int Total)> SearchUsersAsync(UserFilter f, int page, int pageSize, CancellationToken ct)
    {
        var users = db.Users.AsNoTracking().Where(u => u.IsVerified);
        if (f.Role is not null) users = users.Where(u => u.Role == f.Role);
        if (f.Status is not null) users = users.Where(u => u.Status == f.Status);
        if (!string.IsNullOrWhiteSpace(f.Query))
        {
            // Tên gõ không dấu vẫn khớp (f_unaccent); email theo chuỗi con; số điện thoại khớp đúng sau khi chuẩn hóa.
            var pattern = AppDbContext.ContainsPattern(f.Query);
            users = users.Where(u => EF.Functions.ILike(AppDbContext.Unaccent(u.FullName.ToLower()), AppDbContext.Unaccent(pattern))
                || EF.Functions.ILike(u.Email, pattern)
                || (f.Phone != null && u.Phone == f.Phone));
        }

        var total = await users.CountAsync(ct);
        var items = await users.OrderByDescending(u => u.CreatedAt).ThenBy(u => u.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return (items, total);
    }

    public Task<User?> GetUserAsync(Guid id, CancellationToken ct) => db.Users.FirstOrDefaultAsync(u => u.Id == id && u.IsVerified, ct);

    public Task<List<Room>> GetLandlordRoomsAsync(Guid landlordId, CancellationToken ct) =>
        db.Rooms.AsNoTracking().Where(r => r.Property.LandlordId == landlordId).OrderByDescending(r => r.UpdatedAt).ToListAsync(ct);

    public Task<int> CountOpenReportsAsync(string targetType, string targetId, CancellationToken ct) =>
        db.Reports.CountAsync(r => r.TargetType == targetType && r.TargetId == targetId && r.Status == ReportStatus.Open, ct);

    public async Task<(List<ReportGroupRow> Groups, int Total)> GetOpenReportGroupsAsync(
        string? targetType, int page, int pageSize, CancellationToken ct)
    {
        var open = db.Reports.Where(r => r.Status == ReportStatus.Open && (targetType == null || r.TargetType == targetType));
        var groups = open.GroupBy(r => new { r.TargetType, r.TargetId })
            .Select(g => new { g.Key.TargetType, g.Key.TargetId, Count = g.Count(), First = g.Min(r => r.CreatedAt), Last = g.Max(r => r.CreatedAt) });
        var total = await groups.CountAsync(ct);
        // FR-ADM-05: nhiều lượt báo cáo lên đầu; bằng nhau thì đối tượng bị báo cáo lâu nhất lên trước.
        var rows = await groups.OrderByDescending(g => g.Count).ThenBy(g => g.First).ThenBy(g => g.TargetId)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);

        var ids = rows.Select(r => r.TargetId).ToList();
        var reasons = await open.Where(r => ids.Contains(r.TargetId))
            .GroupBy(r => new { r.TargetType, r.TargetId, r.Reason })
            .Select(g => new { g.Key.TargetType, g.Key.TargetId, g.Key.Reason, Count = g.Count() }).ToListAsync(ct);

        return (rows.Select(r => new ReportGroupRow(r.TargetType, r.TargetId, r.Count,
            reasons.Where(x => x.TargetType == r.TargetType && x.TargetId == r.TargetId).ToDictionary(x => x.Reason, x => x.Count),
            r.First, r.Last)).ToList(), total);
    }

    public Task<List<Report>> GetReportsAsync(string targetType, string targetId, CancellationToken ct) =>
        db.Reports.AsNoTracking().IgnoreQueryFilters().Include(r => r.Reporter).Include(r => r.HandledBy)
            .Where(r => r.TargetType == targetType && r.TargetId == targetId)
            .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id).ToListAsync(ct);

    public Task<List<Report>> GetOpenReportsTrackedAsync(string targetType, string targetId, CancellationToken ct) =>
        db.Reports.Where(r => r.TargetType == targetType && r.TargetId == targetId && r.Status == ReportStatus.Open).ToListAsync(ct);

    public Task<Room?> GetRoomAsync(Guid id, CancellationToken ct) =>
        db.Rooms.Include(r => r.Property).ThenInclude(p => p.Landlord).FirstOrDefaultAsync(r => r.Id == id, ct);

    public Task<Review?> GetReviewAsync(Guid id, CancellationToken ct) =>
        db.Reviews.IgnoreQueryFilters().Include(r => r.Reviewer).Include(r => r.Room).FirstOrDefaultAsync(r => r.Id == id, ct);

    public Task<Message?> GetMessageAsync(long id, CancellationToken ct) =>
        db.Messages.IgnoreQueryFilters().Include(m => m.Sender).FirstOrDefaultAsync(m => m.Id == id, ct);

    public Task<Conversation?> GetConversationAsync(Guid id, CancellationToken ct) =>
        db.Conversations.IgnoreQueryFilters().Include(c => c.UserA).Include(c => c.UserB).FirstOrDefaultAsync(c => c.Id == id, ct);

    public Task<RoommateProfile?> GetRoommateProfileAsync(Guid userId, CancellationToken ct) =>
        db.RoommateProfiles.IgnoreQueryFilters().Include(p => p.User).FirstOrDefaultAsync(p => p.UserId == userId, ct);

    public async Task<(List<AuditLog> Logs, int Total)> GetAuditLogsAsync(AuditLogFilter f, int page, int pageSize, CancellationToken ct)
    {
        var logs = db.AuditLogs.AsNoTracking().IgnoreQueryFilters().Include(l => l.Actor).AsQueryable();
        if (f.ActorId is not null) logs = logs.Where(l => l.ActorId == f.ActorId);
        if (f.Action is not null) logs = logs.Where(l => l.Action == f.Action);
        if (f.TargetType is not null) logs = logs.Where(l => l.TargetType == f.TargetType);
        if (f.TargetId is not null) logs = logs.Where(l => l.TargetId == f.TargetId);
        if (f.From is not null) logs = logs.Where(l => l.CreatedAt >= f.From);
        if (f.To is not null) logs = logs.Where(l => l.CreatedAt < f.To);

        var total = await logs.CountAsync(ct);
        var items = await logs.OrderByDescending(l => l.CreatedAt).ThenByDescending(l => l.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return (items, total);
    }
}
