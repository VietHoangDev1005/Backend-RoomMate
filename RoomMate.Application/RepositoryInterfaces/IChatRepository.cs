using RoomMate.Domain.Entities;

namespace RoomMate.Application.RepositoryInterfaces;

/// <summary>Một hội thoại trong danh sách kèm tin cuối và số tin chưa đọc của người xem.</summary>
public record ConversationListItem(Conversation Conversation, Message? LastMessage, int UnreadCount);

/// <summary>Chat (FR-CHAT, BR-30, BR-31), chặn người dùng và báo cáo vi phạm.</summary>
public interface IChatRepository
{
    /// <summary>Phòng chat được: đã duyệt, không bị chủ trọ ẩn, chủ trọ không bị khóa, chưa xóa; có kèm Property.</summary>
    Task<Room?> GetChattableRoomAsync(Guid roomId, CancellationToken ct);

    /// <summary>BR-30: hội thoại của cặp (người thuê, phòng), có kèm Room, Property, UserA, UserB.</summary>
    Task<Conversation?> FindRoomInquiryAsync(Guid roomId, Guid tenantId, CancellationToken ct);

    /// <summary>Tracked, có kèm Room (cả khi phòng đã xóa), Property, UserA, UserB.</summary>
    Task<Conversation?> GetConversationAsync(Guid id, CancellationToken ct);

    void AddConversation(Conversation conversation);

    void AddMessage(Message message);

    /// <summary>Hội thoại của người dùng, tin nhắn mới nhất trước.</summary>
    Task<List<ConversationListItem>> GetConversationsAsync(Guid userId, CancellationToken ct);

    Task<Message?> GetLastMessageAsync(Guid conversationId, CancellationToken ct);

    Task<int> CountUnreadAsync(Guid conversationId, Guid userId, long? lastReadId, CancellationToken ct);

    /// <summary>Tin cũ hơn <paramref name="before"/> (id), mới nhất trước.</summary>
    Task<List<Message>> GetMessagesAsync(Guid conversationId, long? before, int limit, CancellationToken ct);

    Task<bool> MessageBelongsToAsync(long messageId, Guid conversationId, CancellationToken ct);

    /// <summary>Hội thoại chứa tin nhắn; null nếu không có tin này.</summary>
    Task<Guid?> GetMessageConversationIdAsync(long messageId, CancellationToken ct);

    /// <summary>BR-31: <paramref name="blockerId"/> đang chặn <paramref name="blockedId"/>.</summary>
    Task<bool> IsBlockedAsync(Guid blockerId, Guid blockedId, CancellationToken ct);

    Task BlockAsync(Guid blockerId, Guid blockedId, DateTime now, CancellationToken ct);

    Task UnblockAsync(Guid blockerId, Guid blockedId, CancellationToken ct);

    Task<List<UserBlock>> GetBlocksAsync(Guid blockerId, CancellationToken ct);

    /// <summary>BR-36: người này đã có báo cáo đang mở cho đối tượng này.</summary>
    Task<bool> HasOpenReportAsync(Guid reporterId, string targetType, string targetId, CancellationToken ct);

    void AddReport(Report report);

    /// <summary>Tin phòng kèm dãy trọ, có theo dõi thay đổi (để tự ẩn theo BR-36).</summary>
    Task<Room?> GetReportableRoomAsync(Guid roomId, CancellationToken ct);

    Task<Review?> GetVisibleReviewAsync(Guid reviewId, CancellationToken ct);

    /// <summary>Số người khác nhau đang có báo cáo mở cho đối tượng.</summary>
    Task<int> CountOpenReportersAsync(string targetType, string targetId, CancellationToken ct);
}
