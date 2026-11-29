using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;
using RoomMate.Domain.Enums;
using RoomMate.Domain.Exceptions;

namespace RoomMate.Presentation.Controllers;

/// <summary>FR-ADM-07: tiện ích, trường và cơ sở trường. Không có xóa: chỉ ẩn hoặc hiện lại (BR-83).</summary>
[ApiController]
[Authorize(Roles = UserRole.Admin)]
[Route("api/admin")]
public sealed class AdminCatalogController(IAdminCatalogService catalog) : ControllerBase
{
    private const long MaxCsvBytes = 1024 * 1024;

    [HttpGet("amenities")]
    [ProducesResponseType<List<AdminAmenityResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAmenities(CancellationToken ct) => Ok(await catalog.GetAmenitiesAsync(ct));

    [HttpPost("amenities")]
    [ProducesResponseType<AdminAmenityResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateAmenity(AmenityRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await catalog.CreateAmenityAsync(UserId(), request, ct));

    /// <summary>Sửa tên, icon, thứ tự (mã không đổi được).</summary>
    [HttpPut("amenities/{id:int}")]
    [ProducesResponseType<AdminAmenityResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateAmenity(int id, AmenityRequest request, CancellationToken ct) =>
        Ok(await catalog.UpdateAmenityAsync(UserId(), id, request, ct));

    [HttpPatch("amenities/{id:int}/visibility")]
    [ProducesResponseType<AdminAmenityResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> SetAmenityVisibility(int id, VisibilityRequest request, CancellationToken ct) =>
        Ok(await catalog.SetAmenityHiddenAsync(UserId(), id, request.IsHidden, ct));

    /// <summary>Mọi cơ sở trường kể cả đã ẩn; q tìm theo tên.</summary>
    [HttpGet("campuses")]
    [ProducesResponseType<List<CampusResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetCampuses([FromQuery] string? q, CancellationToken ct) => Ok(await catalog.GetCampusesAsync(q, ct));

    [HttpPost("campuses")]
    [ProducesResponseType<CampusResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateCampus(CampusRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await catalog.CreateCampusAsync(UserId(), request, ct));

    [HttpPut("campuses/{id:guid}")]
    [ProducesResponseType<CampusResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateCampus(Guid id, CampusRequest request, CancellationToken ct) =>
        Ok(await catalog.UpdateCampusAsync(UserId(), id, request, ct));

    [HttpPatch("campuses/{id:guid}/visibility")]
    [ProducesResponseType<CampusResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> SetCampusVisibility(Guid id, VisibilityRequest request, CancellationToken ct) =>
        Ok(await catalog.SetCampusHiddenAsync(UserId(), id, request.IsHidden, ct));

    /// <summary>
    /// Import trường và cơ sở từ file CSV UTF-8 (multipart, trường "file", tối đa 1 MB). Dòng tiêu đề:
    /// school_name,school_short_name,school_name_en,campus_name,address,ward_code,latitude,longitude
    /// </summary>
    [HttpPost("campuses/import")]
    [RequestSizeLimit(MaxCsvBytes + 64 * 1024)]
    [ProducesResponseType<CampusImportResult>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ImportCampuses(IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0 || file.Length > MaxCsvBytes)
            throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.")
            { Errors = new Dictionary<string, string[]> { ["file"] = ["Upload a CSV file of at most 1 MB in the \"file\" field."] } };

        using var reader = new StreamReader(file.OpenReadStream(), System.Text.Encoding.UTF8);
        return Ok(await catalog.ImportCampusesAsync(UserId(), await reader.ReadToEndAsync(ct), ct));
    }

    private Guid UserId() => Guid.Parse(User.FindFirst("sub")!.Value);
}
