using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;
using RoomMate.Domain.Enums;

namespace RoomMate.Presentation.Controllers;

/// <summary>Lịch xem phòng (FR-APT-01 đến FR-APT-04).</summary>
[ApiController]
[Authorize]
public sealed class AppointmentsController(IAppointmentService appointments) : ControllerBase
{
    /// <summary>Người thuê đặt lịch xem phòng: { scheduledAt (UTC hoặc có múi giờ), note? }.</summary>
    [HttpPost("api/rooms/{roomId:guid}/appointments")]
    [Authorize(Roles = UserRole.Tenant)]
    [ProducesResponseType<AppointmentResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(Guid roomId, CreateAppointmentRequest request, CancellationToken ct)
    {
        var appointment = await appointments.CreateAsync(UserId(), roomId, request, ct);
        return CreatedAtAction(nameof(Get), new { id = appointment.Id }, appointment);
    }

    /// <summary>Lịch của người thuê đang đăng nhập; status: Pending, Confirmed, Rejected, Cancelled, Expired, Completed.</summary>
    [HttpGet("api/users/me/appointments")]
    [Authorize(Roles = UserRole.Tenant)]
    [ProducesResponseType<List<AppointmentResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetMine([FromQuery] string? status, CancellationToken ct) =>
        Ok(await appointments.GetMineAsTenantAsync(UserId(), status, ct));

    /// <summary>Lịch của chủ trọ; from/to (tối đa 31 ngày) để hiển thị dạng lịch tuần.</summary>
    [HttpGet("api/landlord/appointments")]
    [Authorize(Roles = UserRole.Landlord)]
    [ProducesResponseType<List<AppointmentResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetForLandlord([FromQuery] string? status, [FromQuery] DateTime? from, [FromQuery] DateTime? to,
        CancellationToken ct) =>
        Ok(await appointments.GetMineAsLandlordAsync(UserId(), status, from, to, ct));

    /// <summary>Một lịch của người thuê hoặc chủ trọ liên quan.</summary>
    [HttpGet("api/appointments/{id:guid}")]
    [ProducesResponseType<AppointmentResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) => Ok(await appointments.GetAsync(UserId(), id, ct));

    [HttpPost("api/appointments/{id:guid}/confirm")]
    [Authorize(Roles = UserRole.Landlord)]
    [ProducesResponseType<AppointmentResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Confirm(Guid id, CancellationToken ct) => Ok(await appointments.ConfirmAsync(UserId(), id, ct));

    /// <summary>Chủ trọ từ chối: { reason }.</summary>
    [HttpPost("api/appointments/{id:guid}/reject")]
    [Authorize(Roles = UserRole.Landlord)]
    [ProducesResponseType<AppointmentResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Reject(Guid id, AppointmentReasonRequest request, CancellationToken ct) =>
        Ok(await appointments.RejectAsync(UserId(), id, request, ct));

    /// <summary>Người thuê hoặc chủ trọ hủy trước giờ hẹn: { reason }.</summary>
    [HttpPost("api/appointments/{id:guid}/cancel")]
    [ProducesResponseType<AppointmentResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Cancel(Guid id, AppointmentReasonRequest request, CancellationToken ct) =>
        Ok(await appointments.CancelAsync(UserId(), id, request, ct));

    private Guid UserId() => Guid.Parse(User.FindFirst("sub")!.Value);
}
