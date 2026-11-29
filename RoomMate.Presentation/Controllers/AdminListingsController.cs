using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;
using RoomMate.Domain.Enums;

namespace RoomMate.Presentation.Controllers;

/// <summary>FR-ADM-01, FR-ADM-03, FR-ADM-04: hàng chờ duyệt tin. Admin và Staff (CSKH); vai trò khác nhận 403.</summary>
[ApiController]
[Authorize(Roles = UserRole.AdminOrStaff)]
[Route("api/admin/rooms")]
public sealed class AdminListingsController(IAdminReviewService review) : ControllerBase
{
    /// <summary>Tin Chờ duyệt, gửi duyệt sớm nhất lên đầu, 20 tin mỗi trang; tin sửa lại kèm các trường đã đổi.</summary>
    [HttpGet("pending")]
    [ProducesResponseType<PagedResponse<ReviewRoomResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPending([FromQuery] int page = 1, CancellationToken ct = default) =>
        Ok(await review.GetPendingAsync(page, ct));

    [HttpGet("{id:guid}")]
    [ProducesResponseType<ReviewRoomResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetRoom(Guid id, CancellationToken ct) => Ok(await review.GetRoomAsync(id, ct));

    /// <summary>Duyệt. Gửi kèm room.updatedAt của bản đã xem; chủ trọ sửa sau đó thì trả 409 ROOM_CHANGED.</summary>
    [HttpPost("{id:guid}/approve")]
    [ProducesResponseType<ReviewRoomResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Approve(Guid id, ApproveRoomRequest request, CancellationToken ct) =>
        Ok(await review.ApproveAsync(UserId(), id, request, ct));

    /// <summary>Từ chối kèm ít nhất một lý do (BR-18).</summary>
    [HttpPost("{id:guid}/reject")]
    [ProducesResponseType<ReviewRoomResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Reject(Guid id, RejectRoomRequest request, CancellationToken ct) =>
        Ok(await review.RejectAsync(UserId(), id, request, ct));

    /// <summary>Tạm ẩn tin đã duyệt, bắt buộc có lý do (BR-80).</summary>
    [HttpPost("{id:guid}/suspend")]
    [ProducesResponseType<ReviewRoomResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Suspend(Guid id, SuspendRoomRequest request, CancellationToken ct) =>
        Ok(await review.SuspendAsync(UserId(), id, request, ct));

    /// <summary>Mở lại tin bị tạm ẩn; nếu chủ trọ đã sửa trường quan trọng thì tin về Chờ duyệt.</summary>
    [HttpPost("{id:guid}/reopen")]
    [ProducesResponseType<ReviewRoomResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Reopen(Guid id, CancellationToken ct) => Ok(await review.ReopenAsync(UserId(), id, ct));

    private Guid UserId() => Guid.Parse(User.FindFirst("sub")!.Value);
}
