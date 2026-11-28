using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;
using RoomMate.Domain.Enums;
using RoomMate.Presentation.BackgroundServices;

namespace RoomMate.Presentation.Controllers;

/// <summary>
/// Trang quản trị: dashboard, người dùng, báo cáo vi phạm (Admin và Staff); nhật ký, job nền, tạo Staff (chỉ Admin).
/// Mọi thao tác đổi dữ liệu ghi audit_logs với người làm là Admin hoặc Staff (BR-81).
/// </summary>
[ApiController]
[Authorize(Roles = UserRole.AdminOrStaff)]
[Route("api/admin")]
public sealed class AdminModerationController(
    IAdminDashboardService dashboard,
    IAdminUserService users,
    IAdminReportService reports,
    JobMonitor jobs) : ControllerBase
{
    // ---------- FR-ADM-02 ----------

    /// <summary>Số người dùng, tin đăng, báo cáo đang mở và lượt gọi dịch vụ ngoài hôm nay so với hạn mức (NFR-12).</summary>
    [HttpGet("dashboard")]
    [ProducesResponseType<DashboardResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Dashboard(CancellationToken ct) => Ok(await dashboard.GetAsync(ct));

    // ---------- FR-ADM-06 ----------

    /// <summary>Tìm theo tên (gõ không dấu cũng được), email hoặc số điện thoại; lọc role, status; 20 người mỗi trang.</summary>
    [HttpGet("users")]
    [ProducesResponseType<PagedResponse<AdminUserResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Users(
        [FromQuery] string? q, [FromQuery] string? role, [FromQuery] string? status, [FromQuery] int page = 1, CancellationToken ct = default) =>
        Ok(await users.SearchAsync(q, role, status, page, ct));

    [HttpGet("users/{id:guid}")]
    [ProducesResponseType<AdminUserDetailResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetUser(Guid id, CancellationToken ct) => Ok(await users.GetAsync(id, ct));

    /// <summary>Khóa kèm lý do (BR-82): đăng xuất mọi thiết bị, tin của chủ trọ ngừng hiển thị (BR-07).</summary>
    [HttpPost("users/{id:guid}/lock")]
    [ProducesResponseType<AdminUserResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Lock(Guid id, LockUserRequest request, CancellationToken ct) =>
        Ok(await users.LockAsync(UserId(), IsAdmin(), id, request, ct));

    [HttpPost("users/{id:guid}/unlock")]
    [ProducesResponseType<AdminUserResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Unlock(Guid id, CancellationToken ct) => Ok(await users.UnlockAsync(UserId(), IsAdmin(), id, ct));

    /// <summary>Admin tạo tài khoản Staff (CSKH) đã xác minh, với mật khẩu ban đầu.</summary>
    [HttpPost("staff")]
    [Authorize(Roles = UserRole.Admin)]
    [ProducesResponseType<AdminUserResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateStaff(CreateStaffRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await users.CreateStaffAsync(UserId(), request, ct));

    // ---------- FR-ADM-05 ----------

    /// <summary>Đối tượng có báo cáo đang mở, nhiều lượt báo cáo lên đầu; lọc targetType.</summary>
    [HttpGet("reports")]
    [ProducesResponseType<PagedResponse<ReportGroupResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Reports([FromQuery] string? targetType, [FromQuery] int page = 1, CancellationToken ct = default) =>
        Ok(await reports.GetOpenAsync(targetType, page, ct));

    [HttpGet("reports/{targetType}/{targetId}")]
    [ProducesResponseType<ReportDetailResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetReports(string targetType, string targetId, CancellationToken ct) =>
        Ok(await reports.GetAsync(targetType, targetId, ct));

    /// <summary>{ action: None | HideContent | LockUser, note }: đóng mọi báo cáo đang mở của đối tượng.</summary>
    [HttpPost("reports/{targetType}/{targetId}/resolve")]
    [ProducesResponseType<ResolveReportResult>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Resolve(string targetType, string targetId, ResolveReportRequest request, CancellationToken ct) =>
        Ok(await reports.ResolveAsync(UserId(), IsAdmin(), targetType, targetId, request, ct));

    // ---------- FR-ADM-08, FR-ADM-09: chỉ Admin ----------

    /// <summary>Nhật ký thao tác, mới nhất trước, 50 dòng mỗi trang; lọc actorId, action, targetType, targetId, from, to.</summary>
    [HttpGet("audit-logs")]
    [Authorize(Roles = UserRole.Admin)]
    [ProducesResponseType<PagedResponse<AuditLogResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> AuditLogs([FromQuery] AuditLogFilter filter, [FromQuery] int page = 1, CancellationToken ct = default) =>
        Ok(await dashboard.GetAuditLogsAsync(filter, page, ct));

    /// <summary>Lần chạy gần nhất và kết quả của từng job nền kể từ khi API khởi động.</summary>
    [HttpGet("jobs")]
    [Authorize(Roles = UserRole.Admin)]
    [ProducesResponseType<List<JobStatusResponse>>(StatusCodes.Status200OK)]
    public IActionResult Jobs() => Ok(jobs.Snapshot());

    private Guid UserId() => Guid.Parse(User.FindFirst("sub")!.Value);

    private bool IsAdmin() => User.IsInRole(UserRole.Admin);
}
