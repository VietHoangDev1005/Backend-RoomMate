using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;

namespace RoomMate.Application.ServiceInterfaces;

/// <summary>
/// Chat (FR-CHAT-01 đến FR-CHAT-04, BR-30, BR-31). Hội thoại không thuộc người gọi trả 404. Sự kiện realtime gửi tới cả hai bên:
/// "message" (ChatMessageResponse) khi có tin mới, "read" (ReadReceiptEvent) khi một bên xem tin.
/// </summary>
public interface IChatService
{
    /// <summary>FR-CHAT-01, BR-30: người thuê mở chat với chủ trọ từ một tin; mỗi cặp (người thuê, phòng) một hội thoại.</summary>
    Task<(ConversationResponse Conversation, bool Created)> StartRoomInquiryAsync(Guid tenantId, Guid roomId, CancellationToken ct);

    Task<List<ConversationResponse>> GetConversationsAsync(Guid userId, CancellationToken ct);

    Task<ConversationResponse> GetConversationAsync(Guid userId, Guid conversationId, CancellationToken ct);

    Task<MessagePageResponse> GetMessagesAsync(Guid userId, Guid conversationId, long? before, int limit, CancellationToken ct);

    /// <summary>FR-CHAT-02, FR-CHAT-03: gửi tin; đẩy thông báo tới người nhận khi họ không mở app.</summary>
    Task<ChatMessageResponse> SendAsync(Guid userId, Guid conversationId, SendMessageRequest request, CancellationToken ct);

    /// <summary>FR-CHAT-02: đánh dấu đã xem tới một tin; báo realtime cho bên kia để hiện "Đã xem".</summary>
    Task<ConversationResponse> MarkReadAsync(Guid userId, Guid conversationId, MarkConversationReadRequest request, CancellationToken ct);

    /// <summary>FR-CHAT-04, BR-31: người bị chặn không gửi được tin cho người chặn.</summary>
    Task BlockAsync(Guid userId, Guid targetUserId, CancellationToken ct);

    Task UnblockAsync(Guid userId, Guid targetUserId, CancellationToken ct);

    Task<List<BlockedUserResponse>> GetBlocksAsync(Guid userId, CancellationToken ct);

    /// <summary>FR-CHAT-04, BR-36: báo cáo hội thoại, tin nhắn hoặc người dùng; mỗi người một báo cáo đang mở cho cùng đối tượng.</summary>
    Task<ReportResponse> ReportAsync(Guid userId, CreateReportRequest request, CancellationToken ct);
}
