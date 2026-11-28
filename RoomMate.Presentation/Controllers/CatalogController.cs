using Microsoft.AspNetCore.Mvc;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.DTO.ResponseModel;

namespace RoomMate.Presentation.Controllers;

/// <summary>Danh mục công khai dùng cho form đăng tin và bộ lọc tìm kiếm (không cần đăng nhập).</summary>
[ApiController]
[Route("api")]
public sealed class CatalogController(ICatalogService catalog) : ControllerBase
{
    /// <summary>Tỉnh/thành phố (lấy từ bảng wards).</summary>
    [HttpGet("locations/provinces")]
    [ProducesResponseType<List<ProvinceResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetProvinces(CancellationToken ct) => Ok(await catalog.GetProvincesAsync(ct));

    /// <summary>Xã/phường của một tỉnh.</summary>
    [HttpGet("locations/provinces/{provinceCode}/wards")]
    [ProducesResponseType<List<WardResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetWards(string provinceCode, CancellationToken ct) => Ok(await catalog.GetWardsAsync(provinceCode, ct));

    /// <summary>Một xã/phường, kể cả đã bị sáp nhập: cho biết nó nay thuộc xã/phường nào (dùng cho địa chỉ dãy trọ cũ).</summary>
    [HttpGet("locations/wards/{id:int}")]
    [ProducesResponseType<WardDetailResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetWard(int id, CancellationToken ct) =>
        await catalog.GetWardAsync(id, ct) is { } ward
            ? Ok(ward)
            : NotFound(new { code = "WARD_NOT_FOUND", message = "Ward not found." });

    /// <summary>Cơ sở trường chưa ẩn; q tìm theo tên trường, tên viết tắt hoặc tên cơ sở (gõ không dấu vẫn ra).</summary>
    [HttpGet("campuses")]
    [ProducesResponseType<List<CampusResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetCampuses([FromQuery] string? q, CancellationToken ct) => Ok(await catalog.GetCampusesAsync(q, ct));

    /// <summary>Tiện ích chưa bị ẩn, theo thứ tự hiển thị.</summary>
    [HttpGet("amenities")]
    [ProducesResponseType<List<AmenityResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAmenities(CancellationToken ct) => Ok(await catalog.GetAmenitiesAsync(ct));
}
