using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;
using RoomMate.Domain.Enums;

namespace RoomMate.Presentation.Controllers;

/// <summary>Đánh giá phòng (FR-REV-01 đến FR-REV-03) và Admin ẩn đánh giá vi phạm (BR-35).</summary>
[ApiController]
public sealed class ReviewsController(IReviewService reviews) : ControllerBase
{
    /// <summary>Điểm trung bình, phân bố số sao và các đánh giá đang hiển thị (không cần đăng nhập), 20 mỗi trang.</summary>
    [HttpGet("api/rooms/{roomId:guid}/reviews")]
    [ProducesResponseType<RoomReviewsResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetForRoom(Guid roomId, [FromQuery] int page = 1, CancellationToken ct = default) =>
        Ok(await reviews.GetForRoomAsync(roomId, OptionalUserId(), page, ct));

    /// <summary>Viết đánh giá: { rating 1-5, comment 10-1000 ký tự }.</summary>
    [HttpPost("api/rooms/{roomId:guid}/reviews")]
    [Authorize]
    [ProducesResponseType<ReviewResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(Guid roomId, ReviewRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await reviews.CreateAsync(UserId(), roomId, request, ct));

    /// <summary>Sửa đánh giá của mình trong 7 ngày.</summary>
    [HttpPut("api/reviews/{id:guid}")]
    [Authorize]
    [ProducesResponseType<ReviewResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(Guid id, ReviewRequest request, CancellationToken ct) =>
        Ok(await reviews.UpdateAsync(UserId(), id, request, ct));

    /// <summary>Chủ trọ trả lời một lần: { reply }.</summary>
    [HttpPost("api/reviews/{id:guid}/reply")]
    [Authorize(Roles = UserRole.Landlord)]
    [ProducesResponseType<ReviewResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Reply(Guid id, ReviewReplyRequest request, CancellationToken ct) =>
        Ok(await reviews.ReplyAsync(UserId(), id, request, ct));

    /// <summary>Admin hoặc Staff ẩn đánh giá vi phạm: { reason }.</summary>
    [HttpPost("api/admin/reviews/{id:guid}/hide")]
    [Authorize(Roles = UserRole.AdminOrStaff)]
    [ProducesResponseType<ReviewResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Hide(Guid id, HideReviewRequest request, CancellationToken ct) =>
        Ok(await reviews.SetHiddenAsync(UserId(), id, true, request.Reason, ct));

    [HttpPost("api/admin/reviews/{id:guid}/show")]
    [Authorize(Roles = UserRole.AdminOrStaff)]
    [ProducesResponseType<ReviewResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Show(Guid id, CancellationToken ct) => Ok(await reviews.SetHiddenAsync(UserId(), id, false, null, ct));

    private Guid UserId() => Guid.Parse(User.FindFirst("sub")!.Value);

    private Guid? OptionalUserId() => Guid.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : null;
}
