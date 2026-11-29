using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;
using RoomMate.Domain.Enums;

namespace RoomMate.Presentation.Controllers;

/// <summary>Tìm và xem phòng (FR-SRCH), lưu tin và lịch sử xem (FR-FAV-01, FR-SRCH-10).</summary>
[ApiController]
public sealed class RoomsController(IRoomSearchService rooms) : ControllerBase
{
    /// <summary>Header Khách gửi kèm khi xem phòng để đếm lượt xem theo thiết bị (BR-26).</summary>
    public const string DeviceIdHeader = "X-Device-Id";

    /// <summary>
    /// Tìm phòng (không cần đăng nhập), 20 kết quả mỗi trang. Ví dụ:
    /// ?q=phong gan bach khoa&amp;provinceCode=79&amp;maxRent=3000000&amp;roomTypes=BoardingRoom&amp;amenityIds=1&amp;amenityIds=4&amp;sort=price_asc
    /// </summary>
    [HttpGet("api/rooms")]
    [ProducesResponseType<PagedResponse<RoomCardResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Search([FromQuery] RoomSearchRequest request, CancellationToken ct) =>
        Ok(await rooms.SearchAsync(request, ct));

    /// <summary>
    /// Bản đồ (không cần đăng nhập): mỗi dãy trọ có phòng khớp bộ lọc là một pin với giá thấp nhất, tối đa 500 pin.
    /// Gửi north, south, east, west của khung bản đồ khi bấm "Tìm trong khu vực này".
    /// </summary>
    [HttpGet("api/rooms/map")]
    [ProducesResponseType<List<MapPinResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Map([FromQuery] RoomSearchRequest request, CancellationToken ct) => Ok(await rooms.GetMapAsync(request, ct));

    /// <summary>Trang chi tiết phòng (không cần đăng nhập). Không trả số điện thoại chủ trọ.</summary>
    [HttpGet("api/rooms/{id:guid}")]
    [ProducesResponseType<RoomDetailResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetDetail(Guid id, [FromHeader(Name = DeviceIdHeader)] string? deviceId, CancellationToken ct) =>
        Ok(await rooms.GetDetailAsync(id, OptionalUserId(), deviceId, ct));

    /// <summary>Nút Hiện số: chỉ Người thuê đã đăng nhập (BR-25).</summary>
    [HttpPost("api/rooms/{id:guid}/phone")]
    [Authorize(Roles = UserRole.Tenant)]
    [ProducesResponseType<PhoneRevealResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> RevealPhone(Guid id, CancellationToken ct) => Ok(await rooms.RevealPhoneAsync(id, UserId(), ct));

    /// <summary>Ước tính chi phí một tháng (FR-SRCH-09). electricityKwh mặc định 100; waterM3 chỉ dùng khi nước tính theo m³.</summary>
    [HttpGet("api/rooms/{id:guid}/cost-estimate")]
    [ProducesResponseType<CostEstimateResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> EstimateCost(Guid id, [FromQuery] int occupants = 1, [FromQuery] int? electricityKwh = null,
        [FromQuery] decimal? waterM3 = null, CancellationToken ct = default) =>
        Ok(await rooms.EstimateCostAsync(id, occupants, electricityKwh, waterM3, ct));

    /// <summary>Lưu tin (tối đa 200, BR-37). Lưu lại tin đã lưu không lỗi.</summary>
    [HttpPut("api/users/me/saved-rooms/{roomId:guid}")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Save(Guid roomId, CancellationToken ct)
    {
        await rooms.SaveAsync(UserId(), roomId, ct);
        return NoContent();
    }

    [HttpDelete("api/users/me/saved-rooms/{roomId:guid}")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Unsave(Guid roomId, CancellationToken ct)
    {
        await rooms.UnsaveAsync(UserId(), roomId, ct);
        return NoContent();
    }

    /// <summary>Tin đã lưu, mới nhất trước; tin ngừng hiển thị có isAvailable = false ("Không còn hiển thị").</summary>
    [HttpGet("api/users/me/saved-rooms")]
    [Authorize]
    [ProducesResponseType<List<SavedRoomResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetSaved(CancellationToken ct) => Ok(await rooms.GetSavedAsync(UserId(), ct));

    /// <summary>50 phòng xem gần nhất (FR-SRCH-10).</summary>
    [HttpGet("api/users/me/viewed-rooms")]
    [Authorize]
    [ProducesResponseType<List<SavedRoomResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetViewed(CancellationToken ct) => Ok(await rooms.GetViewedAsync(UserId(), ct));

    private Guid UserId() => Guid.Parse(User.FindFirst("sub")!.Value);

    private Guid? OptionalUserId() => Guid.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : null;
}
