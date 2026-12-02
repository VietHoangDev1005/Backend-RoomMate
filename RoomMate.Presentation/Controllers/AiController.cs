using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;
using RoomMate.Domain.Enums;

namespace RoomMate.Presentation.Controllers;

/// <summary>
/// Tính năng AI (FR-AI) qua Gemini. AI chỉ đề xuất: app hiện kết quả để người dùng sửa và xác nhận (BR-71).
/// Hết lượt trong ngày (BR-70): 429 AI_QUOTA_EXCEEDED kèm retryAfterSeconds tới 0:00 giờ Việt Nam.
/// </summary>
[ApiController]
[Route("api/ai")]
public sealed class AiController(IAiService ai) : ControllerBase
{
    /// <summary>
    /// FR-AI-01: { query: "phòng dưới 3 triệu gần Bách Khoa có máy lạnh" } → bộ lọc cho GET /api/rooms. Khách gửi header X-Device-Id.
    /// AI lỗi thì vẫn 200 với source = Keyword (tìm từ khóa bằng nguyên câu).
    /// </summary>
    [HttpPost("search")]
    [ProducesResponseType<AiSearchResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Search(AiSearchRequest request, [FromHeader(Name = RoomsController.DeviceIdHeader)] string? deviceId,
        CancellationToken ct) =>
        Ok(await ai.ParseSearchAsync(new AiCaller(OptionalUserId(), deviceId, HttpContext.Connection.RemoteIpAddress?.ToString()), request, ct));

    /// <summary>
    /// FR-AI-02: { imageUrl, meterType: Electricity | Water }. Ảnh tải lên Cloudinary trước; gửi lại URL đó khi nộp chỉ số làm bằng chứng.
    /// reading = null: để trống ô số, người dùng tự nhập.
    /// </summary>
    [HttpPost("meter-reading")]
    [Authorize]
    [ProducesResponseType<MeterReadResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ReadMeter(MeterReadRequest request, CancellationToken ct) => Ok(await ai.ReadMeterAsync(UserId(), request, ct));

    /// <summary>FR-AI-03: bản nháp mô tả tiếng Anh từ thông tin phòng đang soạn; gọi lại để "Viết lại". AI lỗi: 503 AI_UNAVAILABLE.</summary>
    [HttpPost("listing-description")]
    [Authorize(Roles = UserRole.Landlord)]
    [ProducesResponseType<ListingDescriptionResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> WriteDescription(ListingDescriptionRequest request, CancellationToken ct) =>
        Ok(await ai.WriteDescriptionAsync(UserId(), request, ct));

    private Guid UserId() => Guid.Parse(User.FindFirst("sub")!.Value);

    private Guid? OptionalUserId() => Guid.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : null;
}
