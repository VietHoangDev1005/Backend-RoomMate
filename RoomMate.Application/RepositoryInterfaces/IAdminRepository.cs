using RoomMate.Domain.Entities;

namespace RoomMate.Application.RepositoryInterfaces;

/// <summary>Một đối tượng bị báo cáo cùng số báo cáo đang mở, đếm theo lý do.</summary>
public record ReportGroupRow(string TargetType, string TargetId, int OpenCount, Dictionary<string, int> Reasons, DateTime FirstAt, DateTime LastAt);

/// <summary>Phone là Query đã chuẩn hóa về +84... nếu Query là số điện thoại.</summary>
public record UserFilter(string? Query, string? Phone, string? Role, string? Status);

public record AuditLogFilter(Guid? ActorId, string? Action, string? TargetType, string? TargetId, DateTime? From, DateTime? To);

/// <summary>Truy vấn cho trang quản trị: dashboard, người dùng, báo cáo vi phạm, nhật ký.</summary>
public interface IAdminRepository
{
    Task<Dictionary<string, int>> CountUsersByRoleAsync(CancellationToken ct);

    /// <summary>Tài khoản đã xác minh tạo từ mốc since.</summary>
    Task<int> CountUsersCreatedSinceAsync(DateTime since, CancellationToken ct);

    Task<Dictionary<string, int>> CountRoomsByApprovalAsync(CancellationToken ct);

    Task<Dictionary<string, int>> CountRoomsByStatusAsync(CancellationToken ct);

    Task<(int Reports, int Targets)> CountOpenReportsAsync(CancellationToken ct);

    /// <summary>NFR-12: số lượt gọi tính vào hạn mức (gồm cả lượt lỗi, trừ lượt dùng lại cache) theo nhà cung cấp.</summary>
    Task<Dictionary<string, int>> CountExternalCallsSinceAsync(DateTime since, CancellationToken ct);

    Task<(List<User> Users, int Total)> SearchUsersAsync(UserFilter filter, int page, int pageSize, CancellationToken ct);

    /// <summary>Tài khoản đã xác minh, có theo dõi thay đổi để khóa hoặc mở khóa.</summary>
    Task<User?> GetUserAsync(Guid id, CancellationToken ct);

    Task<List<Room>> GetLandlordRoomsAsync(Guid landlordId, CancellationToken ct);

    Task<int> CountOpenReportsAsync(string targetType, string targetId, CancellationToken ct);

    Task<(List<ReportGroupRow> Groups, int Total)> GetOpenReportGroupsAsync(string? targetType, int page, int pageSize, CancellationToken ct);

    /// <summary>Mọi báo cáo của đối tượng (cả đã xử lý), mới nhất trước.</summary>
    Task<List<Report>> GetReportsAsync(string targetType, string targetId, CancellationToken ct);

    /// <summary>Báo cáo đang mở của đối tượng, có theo dõi thay đổi.</summary>
    Task<List<Report>> GetOpenReportsTrackedAsync(string targetType, string targetId, CancellationToken ct);

    Task<Room?> GetRoomAsync(Guid id, CancellationToken ct);

    Task<Review?> GetReviewAsync(Guid id, CancellationToken ct);

    /// <summary>Tin nhắn kể cả đã ẩn, có theo dõi thay đổi.</summary>
    Task<Message?> GetMessageAsync(long id, CancellationToken ct);

    Task<Conversation?> GetConversationAsync(Guid id, CancellationToken ct);

    /// <summary>Hồ sơ ở ghép kèm User (kể cả tài khoản đã xóa), có theo dõi thay đổi để tạm ẩn hoặc gỡ tạm ẩn.</summary>
    Task<RoommateProfile?> GetRoommateProfileAsync(Guid userId, CancellationToken ct);

    Task<(List<AuditLog> Logs, int Total)> GetAuditLogsAsync(AuditLogFilter filter, int page, int pageSize, CancellationToken ct);
}
