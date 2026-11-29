namespace RoomMate.Domain.DTO.RequestModel;

/// <summary>
/// FR-APT-01: đặt lịch xem phòng. ScheduledAt là thời điểm UTC (client đổi từ giờ người dùng); phải cách hiện tại ít nhất 2 giờ,
/// trong 14 ngày tới, trong khung 7:00-21:00 giờ Việt Nam (BR-32). Giây bị bỏ, chỉ tính đến phút.
/// </summary>
public record CreateAppointmentRequest(DateTime? ScheduledAt, string? Note);

/// <summary>FR-APT-02, FR-APT-03, BR-33: lý do từ chối hoặc hủy (bắt buộc, tối đa 500 ký tự).</summary>
public record AppointmentReasonRequest(string? Reason);
