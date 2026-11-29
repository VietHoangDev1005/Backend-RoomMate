using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;

namespace RoomMate.Application.ServiceInterfaces;

/// <summary>FR-ADM-03, FR-ADM-04, BR-80: Admin duyệt, từ chối, tạm ẩn, mở lại tin; không sửa nội dung tin.</summary>
public interface IAdminReviewService
{
    Task<PagedResponse<ReviewRoomResponse>> GetPendingAsync(int page, CancellationToken ct);

    Task<ReviewRoomResponse> GetRoomAsync(Guid roomId, CancellationToken ct);

    Task<ReviewRoomResponse> ApproveAsync(Guid adminId, Guid roomId, ApproveRoomRequest request, CancellationToken ct);

    Task<ReviewRoomResponse> RejectAsync(Guid adminId, Guid roomId, RejectRoomRequest request, CancellationToken ct);

    Task<ReviewRoomResponse> SuspendAsync(Guid adminId, Guid roomId, SuspendRoomRequest request, CancellationToken ct);

    Task<ReviewRoomResponse> ReopenAsync(Guid adminId, Guid roomId, CancellationToken ct);
}

/// <summary>FR-ADM-07: tiện ích, trường và cơ sở trường (chỉ ẩn, không xóa - BR-83), import trường từ CSV.</summary>
public interface IAdminCatalogService
{
    Task<List<AdminAmenityResponse>> GetAmenitiesAsync(CancellationToken ct);

    Task<AdminAmenityResponse> CreateAmenityAsync(Guid adminId, AmenityRequest request, CancellationToken ct);

    Task<AdminAmenityResponse> UpdateAmenityAsync(Guid adminId, int id, AmenityRequest request, CancellationToken ct);

    Task<AdminAmenityResponse> SetAmenityHiddenAsync(Guid adminId, int id, bool hidden, CancellationToken ct);

    Task<List<CampusResponse>> GetCampusesAsync(string? query, CancellationToken ct);

    Task<CampusResponse> CreateCampusAsync(Guid adminId, CampusRequest request, CancellationToken ct);

    Task<CampusResponse> UpdateCampusAsync(Guid adminId, Guid id, CampusRequest request, CancellationToken ct);

    Task<CampusResponse> SetCampusHiddenAsync(Guid adminId, Guid id, bool hidden, CancellationToken ct);

    /// <summary>
    /// CSV có dòng tiêu đề: school_name, school_short_name, school_name_en, campus_name, address, ward_code, latitude, longitude.
    /// Khớp cơ sở đã có theo tên trường + tên cơ sở (không phân biệt hoa thường) thì cập nhật, không có thì thêm.
    /// Một dòng sai là bỏ cả file (400 kèm số dòng).
    /// </summary>
    Task<CampusImportResult> ImportCampusesAsync(Guid adminId, string csv, CancellationToken ct);
}

/// <summary>FR-ADM-02 dashboard (Admin và Staff), FR-ADM-08 nhật ký thao tác (chỉ Admin).</summary>
public interface IAdminDashboardService
{
    Task<DashboardResponse> GetAsync(CancellationToken ct);

    Task<PagedResponse<AuditLogResponse>> GetAuditLogsAsync(AuditLogFilter filter, int page, CancellationToken ct);
}

/// <summary>
/// FR-ADM-06, BR-07, BR-82: tìm, xem, khóa và mở khóa người dùng. Staff chỉ khóa được Người thuê và Chủ trọ; chỉ Admin
/// khóa được Staff và tạo tài khoản Staff; không ai khóa được Admin hay tự khóa mình qua API.
/// </summary>
public interface IAdminUserService
{
    Task<PagedResponse<AdminUserResponse>> SearchAsync(string? query, string? role, string? status, int page, CancellationToken ct);

    Task<AdminUserDetailResponse> GetAsync(Guid userId, CancellationToken ct);

    Task<AdminUserResponse> LockAsync(Guid actorId, bool actorIsAdmin, Guid userId, LockUserRequest request, CancellationToken ct);

    Task<AdminUserResponse> UnlockAsync(Guid actorId, bool actorIsAdmin, Guid userId, CancellationToken ct);

    Task<AdminUserResponse> CreateStaffAsync(Guid adminId, CreateStaffRequest request, CancellationToken ct);
}

/// <summary>FR-ADM-05, BR-36: danh sách đối tượng bị báo cáo, xem chi tiết, xử lý một lần cho mọi báo cáo đang mở.</summary>
public interface IAdminReportService
{
    Task<PagedResponse<ReportGroupResponse>> GetOpenAsync(string? targetType, int page, CancellationToken ct);

    Task<ReportDetailResponse> GetAsync(string targetType, string targetId, CancellationToken ct);

    Task<ResolveReportResult> ResolveAsync(Guid actorId, bool actorIsAdmin, string targetType, string targetId, ResolveReportRequest request, CancellationToken ct);
}
