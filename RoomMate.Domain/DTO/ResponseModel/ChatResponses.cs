namespace RoomMate.Domain.DTO.ResponseModel;

/// <summary>Thẻ phòng đính kèm ở đầu cuộc chat (BR-30). IsAvailable = false: tin không còn mở được.</summary>
public record ChatRoomCard(Guid Id, string Title, string? CoverImageUrl, long MonthlyRent, string Status, bool IsAvailable);

public record ChatMessageResponse(long Id, Guid ConversationId, Guid? SenderId, string Type, string? Content, List<string> ImageUrls, DateTime CreatedAt);

/// <summary>
/// Một hội thoại nhìn từ người đang đăng nhập. OtherLastReadMessageId: tin cuối bên kia đã xem (hiện "Đã xem" - FR-CHAT-02).
/// IBlocked: mình đang chặn người kia; BlockedMe: người kia chặn mình (không gửi được tin - BR-31).
/// Chat nhóm của lượt thuê (Type = Household, FR-TEN-06): OtherUser null, Household có tên phòng và các thành viên.
/// </summary>
public record ConversationResponse(
    Guid Id,
    string Type,
    ChatRoomCard? Room,
    PersonSummary? OtherUser,
    ChatMessageResponse? LastMessage,
    int UnreadCount,
    long? MyLastReadMessageId,
    long? OtherLastReadMessageId,
    bool IBlocked,
    bool BlockedMe,
    DateTime? LastMessageAt,
    DateTime CreatedAt,
    HouseholdSummary? Household = null);

/// <summary>Tin nhắn mới nhất trước; NextBefore: gửi lại làm "before" để tải tin cũ hơn, null là hết.</summary>
public record MessagePageResponse(List<ChatMessageResponse> Items, long? NextBefore);

/// <summary>Sự kiện realtime "read": người dùng đã xem tới tin nhắn này.</summary>
public record ReadReceiptEvent(Guid ConversationId, Guid UserId, long LastReadMessageId);

public record BlockedUserResponse(PersonSummary User, DateTime BlockedAt);

public record ReportResponse(Guid Id, string TargetType, string TargetId, string Reason, string Status, DateTime CreatedAt);
