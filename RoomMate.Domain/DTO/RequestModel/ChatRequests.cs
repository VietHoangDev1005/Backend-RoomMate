namespace RoomMate.Domain.DTO.RequestModel;

/// <summary>BR-31: chữ tối đa 2.000 ký tự, tối đa 5 ảnh (URL https JPG/PNG/WEBP đã tải lên Cloudinary); cần ít nhất chữ hoặc ảnh.</summary>
public record SendMessageRequest(string? Content, List<string>? ImageUrls);

/// <summary>FR-CHAT-02 "đã xem": id tin nhắn cuối cùng người dùng đã thấy trong hội thoại.</summary>
public record MarkConversationReadRequest(long? LastMessageId);

/// <summary>
/// Báo cáo vi phạm (FR-CHAT-04). TargetType ở bước này: Conversation, Message, User. Reason: FakeOrScam, WrongInformation,
/// AlreadyRented, Inappropriate, Other; mô tả tùy chọn tối đa 1.000 ký tự.
/// </summary>
public record CreateReportRequest(string? TargetType, string? TargetId, string? Reason, string? Description);
