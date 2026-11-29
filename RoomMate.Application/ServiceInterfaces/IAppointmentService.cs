using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;

namespace RoomMate.Application.ServiceInterfaces;

/// <summary>Lịch xem phòng (FR-APT-01 đến FR-APT-04, BR-32, BR-33). Lịch không thuộc người gọi trả 404 như không tồn tại.</summary>
public interface IAppointmentService
{
    /// <summary>FR-APT-01: người thuê đặt lịch, bắt đầu ở Chờ xác nhận.</summary>
    Task<AppointmentResponse> CreateAsync(Guid tenantId, Guid roomId, CreateAppointmentRequest request, CancellationToken ct);

    Task<AppointmentResponse> GetAsync(Guid userId, Guid appointmentId, CancellationToken ct);

    Task<List<AppointmentResponse>> GetMineAsTenantAsync(Guid tenantId, string? status, CancellationToken ct);

    /// <summary>FR-APT-04: danh sách theo trạng thái; from/to (tối đa 31 ngày) cho dạng lịch tuần.</summary>
    Task<List<AppointmentResponse>> GetMineAsLandlordAsync(Guid landlordId, string? status, DateTime? from, DateTime? to, CancellationToken ct);

    /// <summary>FR-APT-02: chủ trọ xác nhận lịch Chờ xác nhận, trước giờ hẹn.</summary>
    Task<AppointmentResponse> ConfirmAsync(Guid landlordId, Guid appointmentId, CancellationToken ct);

    /// <summary>FR-APT-02: chủ trọ từ chối lịch Chờ xác nhận, kèm lý do.</summary>
    Task<AppointmentResponse> RejectAsync(Guid landlordId, Guid appointmentId, AppointmentReasonRequest request, CancellationToken ct);

    /// <summary>FR-APT-03: một trong hai bên hủy lịch Chờ xác nhận hoặc Đã xác nhận, trước giờ hẹn, kèm lý do.</summary>
    Task<AppointmentResponse> CancelAsync(Guid userId, Guid appointmentId, AppointmentReasonRequest request, CancellationToken ct);

    /// <summary>BR-33: chuyển lịch quá giờ sang Hết hạn hoặc Đã diễn ra; dùng cho job nền.</summary>
    Task<(int Expired, int Completed)> UpdateStatusesAsync(CancellationToken ct);
}
