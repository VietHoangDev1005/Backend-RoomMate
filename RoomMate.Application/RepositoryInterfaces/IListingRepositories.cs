using RoomMate.Domain.DTO.ResponseModel;
using RoomMate.Domain.Entities;

namespace RoomMate.Application.RepositoryInterfaces;

/// <summary>Danh mục: tỉnh, xã/phường (chỉ trả xã/phường đang dùng, trừ khi ghi rõ), tiện ích.</summary>
public interface ICatalogRepository
{
    Task<List<ProvinceResponse>> GetProvincesAsync(CancellationToken ct);

    Task<List<WardResponse>> GetWardsAsync(string provinceCode, CancellationToken ct);

    /// <summary>Xã/phường theo id, kể cả đã ngừng (bên gọi tự kiểm tra RetiredAt).</summary>
    Task<Ward?> GetWardAsync(int id, CancellationToken ct);

    /// <summary>Mọi xã/phường, kể cả đã ngừng (tracked, để đồng bộ).</summary>
    Task<List<Ward>> GetAllWardsForSyncAsync(CancellationToken ct);

    void AddWard(Ward ward);

    /// <summary>BR-83: tiện ích bị ẩn không xuất hiện trong lựa chọn mới.</summary>
    Task<List<Amenity>> GetVisibleAmenitiesAsync(CancellationToken ct);
}

/// <summary>Dãy trọ và phòng của chủ trọ. Mọi hàm Get chỉ trả bản ghi thuộc <c>landlordId</c> và chưa xóa.</summary>
public interface IListingRepository
{
    void AddProperty(Property property);

    void AddRoom(Room room);

    /// <summary>Có kèm Ward (tracked, để sửa).</summary>
    Task<Property?> GetPropertyAsync(Guid id, Guid landlordId, CancellationToken ct);

    Task<List<(Property Property, int RoomCount)>> GetPropertiesAsync(Guid landlordId, CancellationToken ct);

    Task<int> CountRoomsAsync(Guid propertyId, CancellationToken ct);

    /// <summary>Có kèm Property (tracked, để sửa).</summary>
    Task<Room?> GetRoomAsync(Guid id, Guid landlordId, CancellationToken ct);

    /// <summary>FR-LIST-06: lọc theo dãy, trạng thái duyệt, trạng thái phòng; mới cập nhật trước.</summary>
    Task<List<Room>> GetRoomsAsync(Guid landlordId, Guid? propertyId, string? approvalStatus, string? status, CancellationToken ct);

    Task<bool> RoomHasActiveTenancyAsync(Guid roomId, CancellationToken ct);

    Task<bool> PropertyHasActiveTenancyAsync(Guid propertyId, CancellationToken ct);

    /// <summary>BR-11: đổi địa chỉ hoặc vị trí ghim đưa mọi phòng Đã duyệt của dãy về Chờ duyệt.</summary>
    Task ResubmitApprovedRoomsAsync(Guid propertyId, DateTime now, CancellationToken ct);

    /// <summary>BR-22: vị trí đổi thì xóa thời gian đi đã tính, để tính lại.</summary>
    Task ClearTravelTimesAsync(Guid propertyId, CancellationToken ct);

    /// <summary>BR-17: xóa mềm mọi phòng của dãy.</summary>
    Task SoftDeleteRoomsAsync(Guid propertyId, DateTime now, CancellationToken ct);

    /// <summary>BR-14: phòng Sắp trống đến ngày trống thì chuyển Còn trống; trả về số phòng đã đổi.</summary>
    Task<int> PromoteAvailableSoonAsync(DateOnly today, CancellationToken ct);

    /// <summary>BR-15: tin Đã duyệt đang hiển thị không xác nhận từ trước <paramref name="cutoff"/> thì chuyển Ẩn.</summary>
    Task<int> HideStaleRoomsAsync(DateTime cutoff, CancellationToken ct);
}
