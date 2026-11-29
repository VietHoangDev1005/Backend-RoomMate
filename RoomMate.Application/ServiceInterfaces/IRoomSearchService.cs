using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;

namespace RoomMate.Application.ServiceInterfaces;

/// <summary>Người xem tìm và xem phòng (FR-SRCH-01 đến 10) và lưu tin (FR-FAV-01).</summary>
public interface IRoomSearchService
{
    Task<PagedResponse<RoomCardResponse>> SearchAsync(RoomSearchRequest request, CancellationToken ct);

    /// <summary>FR-SRCH-06: pin bản đồ theo cùng bộ lọc với danh sách, thường kèm khung bản đồ (north, south, east, west).</summary>
    Task<List<MapPinResponse>> GetMapAsync(RoomSearchRequest request, CancellationToken ct);

    /// <summary>
    /// Trang chi tiết; ghi một lượt xem (BR-26) cho người đã đăng nhập hoặc Khách có mã thiết bị. Chủ trọ xem tin của mình
    /// không được tính. 404 nếu tin không mở được.
    /// </summary>
    Task<RoomDetailResponse> GetDetailAsync(Guid roomId, Guid? userId, string? deviceId, CancellationToken ct);

    /// <summary>BR-25: chỉ Người thuê đã đăng nhập; mỗi lần bấm được ghi vào thống kê.</summary>
    Task<PhoneRevealResponse> RevealPhoneAsync(Guid roomId, Guid userId, CancellationToken ct);

    Task<CostEstimateResponse> EstimateCostAsync(Guid roomId, int occupants, int? electricityKwh, decimal? waterM3, CancellationToken ct);

    Task SaveAsync(Guid userId, Guid roomId, CancellationToken ct);

    Task UnsaveAsync(Guid userId, Guid roomId, CancellationToken ct);

    Task<List<SavedRoomResponse>> GetSavedAsync(Guid userId, CancellationToken ct);

    Task<List<SavedRoomResponse>> GetViewedAsync(Guid userId, CancellationToken ct);
}
