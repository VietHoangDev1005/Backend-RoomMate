using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;

namespace RoomMate.Application.ServiceInterfaces;

/// <summary>FR-ADM-03, FR-ADM-04, BR-80: Admin duyệt, từ chối, tạm ẩn, mở lại tin; không sửa nội dung tin.</summary>
public interface IAdminReviewService
{
    Task<PagedResponse<ReviewRoomResponse>> GetPendingAsync(int page, CancellationToken ct);

    Task<ReviewRoomResponse> GetRoomAsync(Guid roomId, CancellationToken ct);

    Task<ReviewRoomResponse> ApproveAsync(Guid adminId, Guid roomId, ApproveRoomRequest request, CancellationToken ct);

    Task<ReviewRoomResponse> RejectAsync(Guid adminId, Guid roomId, RejectRoomRequest request, CancellationToken ct);

    Task<ReviewRoomResponse> SuspendAsync(Guid adminId, Guid roomId, SuspendRoomRequest request, CancellationToken ct);

    Task<ReviewRoomResponse> ReopenAsync(Guid adminId, Guid roomId, CancellationToken ct);
}

/// <summary>FR-ADM-07: tiện ích, trường và cơ sở trường (chỉ ẩn, không xóa - BR-83), import trường từ CSV.</summary>
public interface IAdminCatalogService
{
    Task<List<AdminAmenityResponse>> GetAmenitiesAsync(CancellationToken ct);

    Task<AdminAmenityResponse> CreateAmenityAsync(Guid adminId, AmenityRequest request, CancellationToken ct);

    Task<AdminAmenityResponse> UpdateAmenityAsync(Guid adminId, int id, AmenityRequest request, CancellationToken ct);

    Task<AdminAmenityResponse> SetAmenityHiddenAsync(Guid adminId, int id, bool hidden, CancellationToken ct);

    Task<List<CampusResponse>> GetCampusesAsync(string? query, CancellationToken ct);

    Task<CampusResponse> CreateCampusAsync(Guid adminId, CampusRequest request, CancellationToken ct);

    Task<CampusResponse> UpdateCampusAsync(Guid adminId, Guid id, CampusRequest request, CancellationToken ct);

    Task<CampusResponse> SetCampusHiddenAsync(Guid adminId, Guid id, bool hidden, CancellationToken ct);

    /// <summary>
    /// CSV có dòng tiêu đề: school_name, school_short_name, school_name_en, campus_name, address, ward_code, latitude, longitude.
    /// Khớp cơ sở đã có theo tên trường + tên cơ sở (không phân biệt hoa thường) thì cập nhật, không có thì thêm.
    /// Một dòng sai là bỏ cả file (400 kèm số dòng).
    /// </summary>
    Task<CampusImportResult> ImportCampusesAsync(Guid adminId, string csv, CancellationToken ct);
}
