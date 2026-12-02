using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;
using RoomMate.Domain.Enums;

namespace RoomMate.Presentation.Controllers;

/// <summary>Dãy trọ và phòng của chủ trọ đang đăng nhập (FR-LIST-01 đến FR-LIST-06).</summary>
[ApiController]
[Authorize(Roles = UserRole.Landlord)]
[Route("api/landlord")]
public sealed class LandlordListingsController(IListingService listings) : ControllerBase
{
    [HttpPost("properties")]
    [ProducesResponseType<PropertyResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateProperty(PropertyRequest request, CancellationToken ct)
    {
        var property = await listings.CreatePropertyAsync(UserId(), request, ct);
        return CreatedAtAction(nameof(GetProperty), new { id = property.Id }, property);
    }

    [HttpGet("properties")]
    [ProducesResponseType<List<PropertyResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetProperties(CancellationToken ct) => Ok(await listings.GetPropertiesAsync(UserId(), ct));

    [HttpGet("properties/{id:guid}")]
    [ProducesResponseType<PropertyResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetProperty(Guid id, CancellationToken ct) => Ok(await listings.GetPropertyAsync(UserId(), id, ct));

    /// <summary>Sửa dãy trọ (gửi đủ các trường). Đổi địa chỉ hoặc vị trí ghim đưa các phòng đã duyệt về Chờ duyệt.</summary>
    [HttpPut("properties/{id:guid}")]
    [ProducesResponseType<PropertyResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateProperty(Guid id, PropertyRequest request, CancellationToken ct) =>
        Ok(await listings.UpdatePropertyAsync(UserId(), id, request, ct));

    /// <summary>Xóa mềm dãy trọ cùng mọi phòng; bị chặn khi có lượt thuê đang hoạt động.</summary>
    [HttpDelete("properties/{id:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> DeleteProperty(Guid id, CancellationToken ct)
    {
        await listings.DeletePropertyAsync(UserId(), id, ct);
        return NoContent();
    }

    /// <summary>Tạo phòng và gửi duyệt. Status khi tạo: Available hoặc AvailableSoon (kèm availableFrom).</summary>
    [HttpPost("properties/{id:guid}/rooms")]
    [ProducesResponseType<RoomResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateRoom(Guid id, RoomRequest request, CancellationToken ct)
    {
        var room = await listings.CreateRoomAsync(UserId(), id, request, ct);
        return CreatedAtAction(nameof(GetRoom), new { id = room.Id }, room);
    }

    /// <summary>Phòng của tôi, lọc theo dãy, trạng thái duyệt và trạng thái phòng.</summary>
    [HttpGet("rooms")]
    [ProducesResponseType<List<RoomResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetRooms([FromQuery] Guid? propertyId, [FromQuery] string? approvalStatus, [FromQuery] string? status, CancellationToken ct) =>
        Ok(await listings.GetRoomsAsync(UserId(), propertyId, approvalStatus, status, ct));

    [HttpGet("rooms/{id:guid}")]
    [ProducesResponseType<RoomResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetRoom(Guid id, CancellationToken ct) => Ok(await listings.GetRoomAsync(UserId(), id, ct));

    /// <summary>FR-LIST-08: lượt xem, lượt bấm Hiện số, lượt lưu, cuộc chat, lịch hẹn của phòng trong 7 và 30 ngày.</summary>
    [HttpGet("rooms/{id:guid}/stats")]
    [ProducesResponseType<RoomStatsResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetRoomStats(Guid id, CancellationToken ct) => Ok(await listings.GetRoomStatsAsync(UserId(), id, ct));

    /// <summary>Sửa phòng (gửi đủ các trường; status bị bỏ qua, dùng PATCH status).</summary>
    [HttpPut("rooms/{id:guid}")]
    [ProducesResponseType<RoomResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateRoom(Guid id, RoomRequest request, CancellationToken ct) =>
        Ok(await listings.UpdateRoomAsync(UserId(), id, request, ct));

    [HttpPatch("rooms/{id:guid}/status")]
    [ProducesResponseType<RoomResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateRoomStatus(Guid id, RoomStatusRequest request, CancellationToken ct) =>
        Ok(await listings.UpdateRoomStatusAsync(UserId(), id, request, ct));

    [HttpPost("rooms/{id:guid}/confirm-available")]
    [ProducesResponseType<RoomResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ConfirmRoomAvailable(Guid id, CancellationToken ct) =>
        Ok(await listings.ConfirmRoomAvailableAsync(UserId(), id, ct));

    [HttpDelete("rooms/{id:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> DeleteRoom(Guid id, CancellationToken ct)
    {
        await listings.DeleteRoomAsync(UserId(), id, ct);
        return NoContent();
    }

    private Guid UserId() => Guid.Parse(User.FindFirst("sub")!.Value);
}
