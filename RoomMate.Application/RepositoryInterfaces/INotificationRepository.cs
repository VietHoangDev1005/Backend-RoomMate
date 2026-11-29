using RoomMate.Domain.Entities;

namespace RoomMate.Application.RepositoryInterfaces;

/// <summary>Lịch xem phòng sắp tới cần nhắc (FR-APT-05).</summary>
public record DueAppointmentReminder(Guid AppointmentId, Guid RoomId, Guid TenantId, Guid LandlordId, string RoomTitle, DateTime ScheduledAt);

/// <summary>Tin cần nhắc xác nhận còn trống (BR-15).</summary>
public record DueListingReminder(Guid RoomId, Guid LandlordId, string RoomTitle);

/// <summary>Bảng notifications và token FCM trên refresh_tokens.</summary>
public interface INotificationRepository
{
    void Add(Notification notification);

    /// <summary>Mới nhất trước; before là id (uuidv7 tăng theo thời gian) của thông báo cuối trang trước.</summary>
    Task<List<Notification>> GetPageAsync(Guid userId, Guid? before, int limit, CancellationToken ct);

    Task<int> CountUnreadAsync(Guid userId, CancellationToken ct);

    Task<bool> MarkReadAsync(Guid userId, Guid notificationId, DateTime now, CancellationToken ct);

    Task MarkAllReadAsync(Guid userId, DateTime now, CancellationToken ct);

    /// <summary>BR-38.</summary>
    Task<int> DeleteOlderThanAsync(DateTime cutoff, CancellationToken ct);

    /// <summary>Token FCM của các phiên đăng nhập còn hiệu lực (chưa thu hồi, chưa hết hạn).</summary>
    Task<List<string>> GetPushTokensAsync(Guid userId, DateTime now, CancellationToken ct);

    /// <summary>
    /// Gắn token FCM vào phiên có refresh token này của người dùng; một máy chỉ thuộc một phiên nên token bị gỡ khỏi các phiên khác
    /// (máy dùng chung: người đăng nhập trước không nhận thông báo của người sau). False nếu phiên không còn hiệu lực.
    /// </summary>
    Task<bool> SetPushTokenAsync(Guid userId, string refreshTokenHash, string fcmToken, string platform, DateTime now, CancellationToken ct);

    Task RemovePushTokenAsync(Guid userId, string refreshTokenHash, CancellationToken ct);

    Task ClearPushTokensAsync(IEnumerable<string> fcmTokens, CancellationToken ct);

    /// <summary>Lịch Đã xác nhận diễn ra trong <paramref name="window"/> tới mà chưa được nhắc.</summary>
    Task<List<DueAppointmentReminder>> GetDueAppointmentRemindersAsync(DateTime now, TimeSpan window, CancellationToken ct);

    /// <summary>Tin Đã duyệt đang hiển thị chưa xác nhận từ trước <paramref name="cutoff"/> và chưa được nhắc kể từ lần xác nhận cuối.</summary>
    Task<List<DueListingReminder>> GetDueListingRemindersAsync(DateTime cutoff, CancellationToken ct);
}
