using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;

namespace RoomMate.Application.ServiceInterfaces;

/// <summary>Một thông báo đẩy chờ gửi (FCM). Data đi kèm để app mở đúng màn hình: luôn có "type" và "notificationId".</summary>
public record PushMessage(Guid UserId, string Type, string Title, string Body, IReadOnlyDictionary<string, string> Data);

/// <summary>Gửi sự kiện realtime tới các kết nối đang mở của người dùng (SignalR, hub /hubs/realtime).</summary>
public interface IRealtimePublisher
{
    Task SendToUserAsync(Guid userId, string eventName, object payload, CancellationToken ct);

    /// <summary>Người dùng đang mở app hoặc web (có kết nối realtime).</summary>
    bool IsOnline(Guid userId);
}

/// <summary>Hàng đợi gửi đẩy trong bộ nhớ: request không phải chờ Firebase trả lời.</summary>
public interface IPushQueue
{
    void Enqueue(PushMessage message);
}

/// <summary>Firebase Cloud Messaging.</summary>
public interface IPushSender
{
    bool IsConfigured { get; }

    /// <summary>Gửi tới nhiều thiết bị; trả về các token không còn hợp lệ (gỡ app, đăng ký lại) để xóa khỏi database.</summary>
    Task<List<string>> SendAsync(IReadOnlyList<string> tokens, PushMessage message, CancellationToken ct);
}

/// <summary>
/// Trung tâm thông báo (FR-NOTI-01 đến FR-NOTI-03, BR-38). Mỗi thông báo: lưu vào database (theo ngôn ngữ người nhận - NFR-16),
/// gửi realtime, rồi xếp hàng gửi đẩy FCM (bỏ qua loại người dùng đã tắt).
/// </summary>
public interface INotificationService
{
    /// <param name="args">Giá trị chèn vào nội dung: room, name, time (UTC, hiển thị theo giờ Việt Nam), reason.</param>
    /// <param name="data">Id để app mở đúng màn hình.</param>
    Task NotifyAsync(Guid userId, string type, IReadOnlyDictionary<string, string> args, IReadOnlyDictionary<string, string> data,
        CancellationToken ct);

    /// <summary>Đẩy thông báo mà không lưu vào trung tâm thông báo (tin nhắn chat: đã có danh sách hội thoại).</summary>
    Task PushOnlyAsync(Guid userId, string type, IReadOnlyDictionary<string, string> args, IReadOnlyDictionary<string, string> data,
        CancellationToken ct);

    Task<NotificationPageResponse> GetPageAsync(Guid userId, Guid? before, int limit, CancellationToken ct);

    Task<UnreadCountResponse> GetUnreadCountAsync(Guid userId, CancellationToken ct);

    Task MarkReadAsync(Guid userId, Guid notificationId, CancellationToken ct);

    Task MarkAllReadAsync(Guid userId, CancellationToken ct);

    Task RegisterPushTokenAsync(Guid userId, PushTokenRequest request, CancellationToken ct);

    Task RemovePushTokenAsync(Guid userId, RemovePushTokenRequest request, CancellationToken ct);

    Task<NotificationSettingsResponse> GetSettingsAsync(Guid userId, CancellationToken ct);

    Task<NotificationSettingsResponse> UpdateSettingsAsync(Guid userId, NotificationSettingsRequest request, CancellationToken ct);

    /// <summary>Gửi một tin trong hàng đợi đẩy tới mọi thiết bị đang đăng nhập của người nhận; dùng cho job nền.</summary>
    Task DispatchPushAsync(PushMessage message, CancellationToken ct);

    /// <summary>
    /// Việc định kỳ: nhắc lịch xem phòng trước 2 giờ (FR-APT-05), nhắc xác nhận còn trống sau 30 ngày (BR-15), xóa thông báo
    /// quá 90 ngày (BR-38).
    /// </summary>
    Task<(int AppointmentReminders, int ListingReminders, int Deleted)> RunScheduledAsync(CancellationToken ct);
}
