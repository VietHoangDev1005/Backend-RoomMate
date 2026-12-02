using Microsoft.EntityFrameworkCore;
using Npgsql;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Domain.Entities;
using RoomMate.Domain.Enums;
using RoomMate.Infrastructure.DBContext;

namespace RoomMate.Infrastructure.Repositories;

public sealed class RoommateRepository(AppDbContext db) : IRoommateRepository
{
    private const string PairIndex = "ux_conversations_roommate_pair";

    /// <summary>
    /// Hồ sơ đang hiển thị: đang bật, không bị tạm ẩn (khớp index ix_roommate_profiles_matching), chủ hồ sơ không bị khóa.
    /// User có query filter xóa mềm nên hồ sơ của tài khoản đã xóa cũng bị loại.
    /// </summary>
    private IQueryable<RoommateProfile> Visible() => db.RoommateProfiles.Where(p =>
        p.IsActive && p.SuspendedAt == null && p.User.Status == UserStatus.Active && p.User.DeletedAt == null);

    private static IQueryable<RoommateProfile> WithDetails(IQueryable<RoommateProfile> profiles) =>
        profiles.Include(p => p.User).Include(p => p.Campus).ThenInclude(c => c!.Ward);

    // ----- Hồ sơ -----

    public Task<RoommateProfile?> GetProfileAsync(Guid userId, CancellationToken ct) =>
        WithDetails(db.RoommateProfiles).FirstOrDefaultAsync(p => p.UserId == userId, ct);

    public void AddProfile(RoommateProfile profile) => db.RoommateProfiles.Add(profile);

    public Task<RoommateProfile?> GetVisibleProfileAsync(Guid userId, CancellationToken ct) =>
        WithDetails(Visible()).AsNoTracking().FirstOrDefaultAsync(p => p.UserId == userId, ct);

    public Task<List<Ward>> GetWardsAsync(IReadOnlyCollection<int> ids, CancellationToken ct) =>
        ids.Count == 0 ? Task.FromResult(new List<Ward>()) : db.Wards.AsNoTracking().Where(w => ids.Contains(w.Id)).ToListAsync(ct);

    public Task<List<RoommateProfile>> FindMatchesAsync(RoommateProfile profile, RoommateMatchFilter f, CancellationToken ct)
    {
        var id = profile.UserId;
        var gender = profile.User.Gender;
        var preferred = profile.PreferredGender;
        var campusId = profile.CampusId;
        var wardIds = profile.PreferredWardIds.ToArray();
        var (budgetMin, budgetMax) = (profile.BudgetMin, profile.BudgetMax);

        // Phải khớp RoommateScorer.IsMatch. Cùng tỉnh dùng index ix_roommate_profiles_matching; xã/phường chung dùng toán tử &&
        // trên GIN index ix_roommate_profiles_wards.
        var q = Visible().Where(p => p.UserId != id && p.ProvinceCode == profile.ProvinceCode
            // (a) giới tính hai chiều; giới tính Other hoặc chưa khai chỉ hợp "Any".
            && (p.PreferredGender == PreferredGender.Any || p.PreferredGender == gender)
            && (preferred == PreferredGender.Any || p.User.Gender == preferred)
            // (b) ngân sách giao nhau (chạm ở biên vẫn tính).
            && p.BudgetMin <= budgetMax && budgetMin <= p.BudgetMax
            // (c) cùng trường, hoặc có chung ít nhất một xã/phường.
            && ((campusId != null && p.CampusId == campusId) || p.PreferredWardIds.Any(w => wardIds.Contains(w)))
            // BR-31: chặn theo cả hai chiều.
            && !db.UserBlocks.Any(b => b.Kind == BlockKind.Block
                && ((b.BlockerId == id && b.BlockedId == p.UserId) || (b.BlockerId == p.UserId && b.BlockedId == id))));

        q = f.HiddenByCandidate
            ? q.Where(p => !db.UserBlocks.Any(b => b.Kind == BlockKind.HideRoommate && b.BlockerId == p.UserId && b.BlockedId == id))
            : q.Where(p => !db.UserBlocks.Any(b => b.Kind == BlockKind.HideRoommate && b.BlockerId == id && b.BlockedId == p.UserId));
        if (f.CampusId is { } campus) q = q.Where(p => p.CampusId == campus);
        if (f.BudgetMin is { } min) q = q.Where(p => p.BudgetMax >= min);
        if (f.BudgetMax is { } max) q = q.Where(p => p.BudgetMin <= max);
        if (f.HasRoom is { } hasRoom) q = q.Where(p => p.HasRoom == hasRoom);

        return WithDetails(q).AsNoTracking().OrderByDescending(p => p.UpdatedAt).Take(f.Limit).ToListAsync(ct);
    }

    public Task<Room?> GetPublicRoomAsync(Guid roomId, CancellationToken ct) =>
        db.Rooms.AsNoTracking().Include(r => r.Property).ThenInclude(p => p.Ward)
            .FirstOrDefaultAsync(r => r.Id == roomId && r.ApprovalStatus == ApprovalStatus.Approved
                && (r.Status == RoomStatus.Available || r.Status == RoomStatus.AvailableSoon)
                && r.Property.Landlord.Status == UserStatus.Active, ct);

    public Task<Tenancy?> GetMemberTenancyAsync(Guid tenancyId, Guid userId, CancellationToken ct) =>
        db.Tenancies.AsNoTracking()
            .Include(t => t.Room).ThenInclude(r => r!.Property).ThenInclude(p => p.Ward)
            .Include(t => t.Room).ThenInclude(r => r!.Property).ThenInclude(p => p.Landlord)
            .FirstOrDefaultAsync(t => t.Id == tenancyId && t.Status == TenancyStatus.Active
                && t.TenancyMembers.Any(m => m.UserId == userId && m.Status == TenancyMemberStatus.Active), ct);

    // ----- Chặn, ẩn -----

    public Task<bool> IsBlockedEitherWayAsync(Guid a, Guid b, CancellationToken ct) =>
        db.UserBlocks.AnyAsync(x => x.Kind == BlockKind.Block
            && ((x.BlockerId == a && x.BlockedId == b) || (x.BlockerId == b && x.BlockedId == a)), ct);

    public Task<bool> IsHiddenAsync(Guid hiderId, Guid targetId, CancellationToken ct) =>
        db.UserBlocks.AnyAsync(x => x.Kind == BlockKind.HideRoommate && x.BlockerId == hiderId && x.BlockedId == targetId, ct);

    public Task HideAsync(Guid hiderId, Guid targetId, DateTime now, CancellationToken ct) =>
        // Khóa chính (blocker, blocked, kind): ẩn lại không lỗi.
        db.Database.ExecuteSqlAsync($"""
            INSERT INTO user_blocks (blocker_id, blocked_id, kind, created_at) VALUES ({hiderId}, {targetId}, 'HideRoommate', {now})
            ON CONFLICT DO NOTHING
            """, ct);

    public Task UnhideAsync(Guid hiderId, Guid targetId, CancellationToken ct) =>
        db.UserBlocks.Where(x => x.BlockerId == hiderId && x.BlockedId == targetId && x.Kind == BlockKind.HideRoommate).ExecuteDeleteAsync(ct);

    public Task<List<UserBlock>> GetHiddenAsync(Guid hiderId, CancellationToken ct) =>
        db.UserBlocks.AsNoTracking().IgnoreQueryFilters().Include(x => x.Blocked)
            .Where(x => x.BlockerId == hiderId && x.Kind == BlockKind.HideRoommate)
            .OrderByDescending(x => x.CreatedAt)
            .ToListAsync(ct);

    // ----- Lời mời -----

    private IQueryable<Conversation> Invitations() => db.Conversations.Where(c => c.Type == ConversationType.Roommate);

    public Task<List<Conversation>> GetOpenPairAsync(Guid a, Guid b, CancellationToken ct) =>
        Invitations().AsNoTracking()
            .Where(c => ((c.UserAId == a && c.UserBId == b) || (c.UserAId == b && c.UserBId == a))
                && (c.RequestStatus == RoommateRequestStatus.Pending || c.RequestStatus == RoommateRequestStatus.Accepted))
            .ToListAsync(ct);

    public Task<int> CountPendingSentAsync(Guid senderId, DateTime now, CancellationToken ct) =>
        Invitations().CountAsync(c => c.UserAId == senderId && c.RequestStatus == RoommateRequestStatus.Pending && c.RequestExpiresAt > now, ct);

    public Task<DateTime?> GetLastDeclinedAtAsync(Guid senderId, Guid recipientId, CancellationToken ct) =>
        Invitations().Where(c => c.UserAId == senderId && c.UserBId == recipientId && c.RequestStatus == RoommateRequestStatus.Declined)
            .MaxAsync(c => c.RespondedAt, ct);

    public async Task<bool> TryAddInvitationAsync(Conversation invitation, CancellationToken ct)
    {
        db.Conversations.Add(invitation);
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: PairIndex })
        {
            db.Entry(invitation).State = EntityState.Detached;
            return false;
        }
    }

    public Task<Conversation?> GetInvitationAsync(Guid conversationId, CancellationToken ct) =>
        Invitations().AsNoTracking().Include(c => c.UserA).Include(c => c.UserB).FirstOrDefaultAsync(c => c.Id == conversationId, ct);

    public async Task<bool> TransitionAsync(Guid conversationId, string status, DateTime now, CancellationToken ct)
    {
        var responded = status is RoommateRequestStatus.Accepted or RoommateRequestStatus.Declined;
        var accepted = status == RoommateRequestStatus.Accepted;
        return await Invitations().Where(c => c.Id == conversationId && c.RequestStatus == RoommateRequestStatus.Pending)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.RequestStatus, status)
                .SetProperty(c => c.RespondedAt, c => responded ? now : c.RespondedAt)
                .SetProperty(c => c.LastMessageAt, c => accepted ? now : c.LastMessageAt)
                .SetProperty(c => c.UpdatedAt, now), ct) == 1;
    }

    public Task MarkBothReadAsync(Guid conversationId, long messageId, CancellationToken ct) =>
        db.Conversations.Where(c => c.Id == conversationId).ExecuteUpdateAsync(s => s
            .SetProperty(c => c.UserALastReadId, messageId)
            .SetProperty(c => c.UserBLastReadId, messageId), ct);

    public Task<List<Conversation>> GetPendingInvitationsAsync(Guid userId, bool received, DateTime now, CancellationToken ct)
    {
        var q = Invitations().AsNoTracking()
            .Where(c => c.RequestStatus == RoommateRequestStatus.Pending && c.RequestExpiresAt > now
                && !db.UserBlocks.Any(b => b.Kind == BlockKind.Block
                    && ((b.BlockerId == c.UserAId && b.BlockedId == c.UserBId) || (b.BlockerId == c.UserBId && b.BlockedId == c.UserAId))));
        // UserA/UserB có query filter xóa mềm: người đã xóa tài khoản thành null và bị loại.
        q = received
            ? q.Where(c => c.UserBId == userId && c.UserA!.Status == UserStatus.Active && c.UserA.RoommateProfile != null)
            : q.Where(c => c.UserAId == userId && c.UserB!.Status == UserStatus.Active && c.UserB.RoommateProfile != null);
        return q.Include(c => c.UserA).ThenInclude(u => u!.RoommateProfile).ThenInclude(p => p!.Campus)
            .Include(c => c.UserB).ThenInclude(u => u!.RoommateProfile).ThenInclude(p => p!.Campus)
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync(ct);
    }

    public Task<int> ExpireInvitationsAsync(DateTime now, CancellationToken ct) =>
        // Index ix_conversations_roommate_expiry (request_expires_at) WHERE request_status = 'Pending'.
        db.Conversations.Where(c => c.RequestStatus == RoommateRequestStatus.Pending && c.RequestExpiresAt <= now
                && c.Type == ConversationType.Roommate)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.RequestStatus, RoommateRequestStatus.Expired)
                .SetProperty(c => c.UpdatedAt, now), ct);

    // ----- Job -----

    public Task<List<Guid>> GetStaleProfileIdsAsync(DateTime updatedBefore, CancellationToken ct) =>
        // Index ix_roommate_profiles_stale (updated_at) WHERE is_active.
        db.RoommateProfiles.Where(p => p.IsActive && p.UpdatedAt <= updatedBefore).Select(p => p.UserId).ToListAsync(ct);

    public async Task<bool> DeactivateStaleAsync(Guid userId, DateTime updatedBefore, DateTime now, CancellationToken ct) =>
        await db.RoommateProfiles.Where(p => p.UserId == userId && p.IsActive && p.UpdatedAt <= updatedBefore)
            .ExecuteUpdateAsync(s => s
                .SetProperty(p => p.IsActive, false)
                .SetProperty(p => p.DeactivatedAt, now)
                .SetProperty(p => p.UpdatedAt, now), ct) == 1;

    public Task<List<Guid>> GetProfilesToRemindAsync(DateTime updatedBefore, string notificationType, CancellationToken ct) =>
        db.RoommateProfiles
            .Where(p => p.IsActive && p.UpdatedAt <= updatedBefore
                && !db.Notifications.Any(n => n.UserId == p.UserId && n.Type == notificationType && n.CreatedAt > p.UpdatedAt))
            .Select(p => p.UserId)
            .ToListAsync(ct);

    public Task<List<RoommateProfile>> GetNewProfilesAsync(DateTime since, CancellationToken ct) =>
        WithDetails(Visible()).AsNoTracking().Where(p => p.CreatedAt >= since || p.UpdatedAt >= since).ToListAsync(ct);

    public Task<Dictionary<Guid, DateTime>> GetLastNotificationAtAsync(IReadOnlyCollection<Guid> userIds, string notificationType,
        CancellationToken ct) =>
        db.Notifications.Where(n => userIds.Contains(n.UserId) && n.Type == notificationType)
            .GroupBy(n => n.UserId)
            .Select(g => new { UserId = g.Key, At = g.Max(n => n.CreatedAt) })
            .ToDictionaryAsync(x => x.UserId, x => x.At, ct);
}
