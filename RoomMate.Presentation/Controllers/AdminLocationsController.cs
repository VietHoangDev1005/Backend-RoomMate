using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.Enums;
using RoomMate.Presentation.BackgroundServices;

namespace RoomMate.Presentation.Controllers;

/// <summary>Admin chạy đồng bộ danh mục tỉnh/thành, xã/phường ngay (ví dụ ngày nghị quyết sáp nhập có hiệu lực).</summary>
[ApiController]
[Authorize(Roles = UserRole.Admin)]
[Route("api/admin/locations")]
public sealed class AdminLocationsController(WardSyncJob job) : ControllerBase
{
    /// <summary>502 WARD_SYNC_REJECTED nếu dữ liệu nguồn không qua kiểm tra, 503 WARD_SOURCE_UNAVAILABLE nếu nguồn lỗi; khi đó không đổi gì.</summary>
    [HttpPost("sync")]
    [ProducesResponseType<WardSyncResult>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Sync(CancellationToken ct) => Ok(await job.RunOnceAsync(ct));
}
