using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;

namespace RoomMate.Application.ServiceInterfaces;

/// <summary>Danh mục công khai: tỉnh, xã/phường, tiện ích.</summary>
public interface ICatalogService
{
    Task<List<ProvinceResponse>> GetProvincesAsync(CancellationToken ct);

    Task<List<WardResponse>> GetWardsAsync(string provinceCode, CancellationToken ct);

    /// <summary>Xã/phường theo id kể cả đã ngừng, kèm xã/phường hiện hành đã tiếp nhận nó; null nếu không có.</summary>
    Task<WardDetailResponse?> GetWardAsync(int id, CancellationToken ct);

    Task<List<AmenityResponse>> GetAmenitiesAsync(CancellationToken ct);

    /// <summary>Cơ sở trường chưa ẩn, tìm theo tên trường/tên viết tắt/tên cơ sở (gõ không dấu vẫn ra).</summary>
    Task<List<CampusResponse>> GetCampusesAsync(string? query, CancellationToken ct);
}

/// <summary>Đăng tin của chủ trọ (FR-LIST-01 đến FR-LIST-06). Bản ghi không thuộc chủ trọ trả 404 như không tồn tại.</summary>
public interface IListingService
{
    Task<PropertyResponse> CreatePropertyAsync(Guid landlordId, PropertyRequest request, CancellationToken ct);

    Task<List<PropertyResponse>> GetPropertiesAsync(Guid landlordId, CancellationToken ct);

    Task<PropertyResponse> GetPropertyAsync(Guid landlordId, Guid propertyId, CancellationToken ct);

    Task<PropertyResponse> UpdatePropertyAsync(Guid landlordId, Guid propertyId, PropertyRequest request, CancellationToken ct);

    Task DeletePropertyAsync(Guid landlordId, Guid propertyId, CancellationToken ct);

    /// <summary>FR-LIST-02, FR-LIST-03: tạo phòng là gửi duyệt (Chờ duyệt).</summary>
    Task<RoomResponse> CreateRoomAsync(Guid landlordId, Guid propertyId, RoomRequest request, CancellationToken ct);

    Task<List<RoomResponse>> GetRoomsAsync(Guid landlordId, Guid? propertyId, string? approvalStatus, string? status, CancellationToken ct);

    Task<RoomResponse> GetRoomAsync(Guid landlordId, Guid roomId, CancellationToken ct);

    /// <summary>FR-LIST-08.</summary>
    Task<RoomStatsResponse> GetRoomStatsAsync(Guid landlordId, Guid roomId, CancellationToken ct);

    Task<RoomResponse> UpdateRoomAsync(Guid landlordId, Guid roomId, RoomRequest request, CancellationToken ct);

    /// <summary>FR-LIST-04.</summary>
    Task<RoomResponse> UpdateRoomStatusAsync(Guid landlordId, Guid roomId, RoomStatusRequest request, CancellationToken ct);

    /// <summary>FR-LIST-05, BR-15: xác nhận phòng vẫn còn trống.</summary>
    Task<RoomResponse> ConfirmRoomAvailableAsync(Guid landlordId, Guid roomId, CancellationToken ct);

    Task DeleteRoomAsync(Guid landlordId, Guid roomId, CancellationToken ct);
}
