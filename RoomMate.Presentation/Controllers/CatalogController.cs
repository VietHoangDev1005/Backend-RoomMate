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

    /// <summary>Tiện ích chưa bị ẩn, theo thứ tự hiển thị.</summary>
    [HttpGet("amenities")]
    [ProducesResponseType<List<AmenityResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAmenities(CancellationToken ct) => Ok(await catalog.GetAmenitiesAsync(ct));
}
