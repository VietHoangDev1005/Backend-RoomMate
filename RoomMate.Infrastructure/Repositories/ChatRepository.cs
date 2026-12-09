using Microsoft.EntityFrameworkCore;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Domain.Entities;
using RoomMate.Domain.Enums;
using RoomMate.Infrastructure.DBContext;

namespace RoomMate.Infrastructure.Repositories;

public sealed class ChatRepository(AppDbContext db) : IChatRepository
{
    // Phòng bị xóa hoặc người dùng xóa tài khoản sau khi chat: hội thoại cũ vẫn đọc được.
    private IQueryable<Conversation> WithDetails() => db.Conversations.IgnoreQueryFilters()
        .Include(c => c.Room).ThenInclude(r => r!.Property)
        .Include(c => c.UserA)
        .Include(c => c.UserB)
        .Include(c => c.Tenancy).ThenInclude(t => t!.TenancyMembers).ThenInclude(m => m.User);

    public Task<Room?> GetChattableRoomAsync(Guid roomId, CancellationToken ct) =>
        db.Rooms.Include(r => r.Property).FirstOrDefaultAsync(r => r.Id == roomId
            && r.ApprovalStatus == ApprovalStatus.Approved && r.Status != RoomStatus.Hidden
            && r.Property.Landlord.Status == UserStatus.Active, ct);

    public Task<Conversation?> FindRoomInquiryAsync(Guid roomId, Guid tenantId, CancellationToken ct) =>
        WithDetails().FirstOrDefaultAsync(c => c.Type == ConversationType.RoomInquiry && c.RoomId == roomId && c.UserAId == tenantId, ct);

    public Task<Conversation?> GetConversationAsync(Guid id, CancellationToken ct) => WithDetails().FirstOrDefaultAsync(c => c.Id == id, ct);

    public void AddConversation(Conversation conversation) => db.Conversations.Add(conversation);

    public void AddMessage(Message message) => db.Messages.Add(message);

    public async Task<List<ConversationListItem>> GetConversationsAsync(Guid userId, CancellationToken ct)
    {
        var rows = await WithDetails().AsNoTracking()
            .Where(c => c.UserAId == userId || c.UserBId == userId || (c.Type == ConversationType.Household
                && c.Tenancy!.TenancyMembers.Any(m => m.UserId == userId && m.Status == TenancyMemberStatus.Active)))
            // BR-45: lời mời ở ghép chưa được chấp nhận không phải cuộc chat; chỉ hiện ở /api/roommates/invitations.
            .Where(c => c.Type != ConversationType.Roommate || c.RequestStatus == RoommateRequestStatus.Accepted)
            .OrderByDescending(c => c.LastMessageAt ?? c.CreatedAt)
            .Select(c => new
            {
                Conversation = c,
                Last = c.Messages.Where(m => m.DeletedAt == null).OrderByDescending(m => m.Id).FirstOrDefault(),
                // Chưa đọc: tin của người kia có id lớn hơn tin cuối mình đã xem.
                Unread = c.Messages.Count(m => m.DeletedAt == null && m.SenderId != null && m.SenderId != userId
                    && m.Id > ((c.Type == ConversationType.Household
                        ? c.Tenancy!.TenancyMembers.Where(x => x.UserId == userId && x.Status == TenancyMemberStatus.Active)
                            .Select(x => x.LastReadMessageId).FirstOrDefault()
                        : c.UserAId == userId ? c.UserALastReadId : c.UserBLastReadId) ?? 0)),
            })
            .ToListAsync(ct);
        return rows.Select(r => new ConversationListItem(r.Conversation, r.Last, r.Unread)).ToList();
    }

    public Task<Message?> GetLastMessageAsync(Guid conversationId, CancellationToken ct) =>
        db.Messages.AsNoTracking().Where(m => m.ConversationId == conversationId && m.DeletedAt == null)
            .OrderByDescending(m => m.Id).FirstOrDefaultAsync(ct);

    public Task<int> CountUnreadAsync(Guid conversationId, Guid userId, long? lastReadId, CancellationToken ct) =>
        db.Messages.CountAsync(m => m.ConversationId == conversationId && m.DeletedAt == null && m.SenderId != null
            && m.SenderId != userId && m.Id > (lastReadId ?? 0), ct);

    public Task<List<Message>> GetMessagesAsync(Guid conversationId, long? before, int limit, CancellationToken ct) =>
        db.Messages.AsNoTracking()
            .Where(m => m.ConversationId == conversationId && m.DeletedAt == null && (before == null || m.Id < before))
            .OrderByDescending(m => m.Id)
            .Take(limit)
            .ToListAsync(ct);

    public Task<bool> MessageBelongsToAsync(long messageId, Guid conversationId, CancellationToken ct) =>
        db.Messages.AnyAsync(m => m.Id == messageId && m.ConversationId == conversationId, ct);

    public Task<Guid?> GetMessageConversationIdAsync(long messageId, CancellationToken ct) =>
        db.Messages.Where(m => m.Id == messageId).Select(m => (Guid?)m.ConversationId).FirstOrDefaultAsync(ct);

    public Task<bool> IsBlockedAsync(Guid blockerId, Guid blockedId, CancellationToken ct) =>
        db.UserBlocks.AnyAsync(b => b.BlockerId == blockerId && b.BlockedId == blockedId && b.Kind == BlockKind.Block, ct);

    public Task BlockAsync(Guid blockerId, Guid blockedId, DateTime now, CancellationToken ct) =>
        // Chặn lại người đã chặn: không lỗi (khóa chính blocker, blocked, kind).
        db.Database.ExecuteSqlAsync($"""
            INSERT INTO user_blocks (blocker_id, blocked_id, kind, created_at) VALUES ({blockerId}, {blockedId}, 'Block', {now})
            ON CONFLICT DO NOTHING
            """, ct);

    public Task UnblockAsync(Guid blockerId, Guid blockedId, CancellationToken ct) =>
        db.UserBlocks.Where(b => b.BlockerId == blockerId && b.BlockedId == blockedId && b.Kind == BlockKind.Block).ExecuteDeleteAsync(ct);

    public Task<List<UserBlock>> GetBlocksAsync(Guid blockerId, CancellationToken ct) =>
        db.UserBlocks.AsNoTracking().IgnoreQueryFilters().Include(b => b.Blocked)
            .Where(b => b.BlockerId == blockerId && b.Kind == BlockKind.Block)
            .OrderByDescending(b => b.CreatedAt)
            .ToListAsync(ct);

    public Task<bool> HasOpenReportAsync(Guid reporterId, string targetType, string targetId, CancellationToken ct) =>
        db.Reports.AnyAsync(r => r.ReporterId == reporterId && r.TargetType == targetType && r.TargetId == targetId && r.Status == ReportStatus.Open, ct);

    public void AddReport(Report report) => db.Reports.Add(report);

    public Task<Room?> GetReportableRoomAsync(Guid roomId, CancellationToken ct) =>
        db.Rooms.Include(r => r.Property).FirstOrDefaultAsync(r => r.Id == roomId, ct);

    public Task<Review?> GetVisibleReviewAsync(Guid reviewId, CancellationToken ct) =>
        db.Reviews.AsNoTracking().FirstOrDefaultAsync(r => r.Id == reviewId && !r.IsHidden, ct);

    public Task<int> CountOpenReportersAsync(string targetType, string targetId, CancellationToken ct) =>
        db.Reports.Where(r => r.TargetType == targetType && r.TargetId == targetId && r.Status == ReportStatus.Open)
            .Select(r => r.ReporterId).Distinct().CountAsync(ct);
}
