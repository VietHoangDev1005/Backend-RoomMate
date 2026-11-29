using System.Text.Json;

namespace RoomMate.Domain.DTO.ResponseModel;

/// <summary>Một thông báo. Data: id cần để mở màn hình (roomId, appointmentId, reviewId, conversationId...).</summary>
public record NotificationResponse(Guid Id, string Type, string Title, string Body, JsonElement? Data, DateTime? ReadAt, DateTime CreatedAt);

/// <summary>FR-NOTI-01: một trang thông báo mới nhất trước. NextBefore: gửi lại làm "before" để tải trang tiếp; null là hết.</summary>
public record NotificationPageResponse(List<NotificationResponse> Items, int UnreadCount, Guid? NextBefore);

public record UnreadCountResponse(int UnreadCount);

public record NotificationSettingsResponse(List<string> MutedTypes, List<string> AvailableTypes);
