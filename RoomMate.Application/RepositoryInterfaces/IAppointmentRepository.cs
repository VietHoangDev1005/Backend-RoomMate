using RoomMate.Domain.Entities;

namespace RoomMate.Application.RepositoryInterfaces;

/// <summary>Lịch xem phòng (FR-APT, BR-32, BR-33). Mọi Appointment trả về đều kèm Room, Room.Property, Property.Ward, Tenant, Landlord.</summary>
public interface IAppointmentRepository
{
    void Add(Appointment appointment);

    /// <summary>Tracked, để đổi trạng thái.</summary>
    Task<Appointment?> GetAsync(Guid id, CancellationToken ct);

    /// <summary>
    /// Phòng đặt lịch được: đang hiển thị công khai (BR-20: Đã duyệt, Còn trống hoặc Sắp trống, chủ trọ không bị khóa, chưa xóa);
    /// có kèm Property.
    /// </summary>
    Task<Room?> GetBookableRoomAsync(Guid roomId, CancellationToken ct);

    /// <summary>BR-32: người thuê đã có lịch Chờ xác nhận hoặc Đã xác nhận cho phòng này.</summary>
    Task<bool> HasActiveForRoomAsync(Guid tenantId, Guid roomId, CancellationToken ct);

    /// <summary>BR-32: số lịch Chờ xác nhận của người thuê.</summary>
    Task<int> CountPendingAsync(Guid tenantId, CancellationToken ct);

    /// <summary>Lịch của người thuê, giờ hẹn gần nhất trước; status null là mọi trạng thái.</summary>
    Task<List<Appointment>> GetForTenantAsync(Guid tenantId, string? status, CancellationToken ct);

    /// <summary>FR-APT-04: lịch của chủ trọ theo trạng thái và khoảng thời gian (dạng lịch tuần), giờ hẹn sớm nhất trước.</summary>
    Task<List<Appointment>> GetForLandlordAsync(Guid landlordId, string? status, DateTime? from, DateTime? to, CancellationToken ct);

    /// <summary>BR-33: lịch Chờ xác nhận đã đến giờ hẹn mà chưa xác nhận (tracked, để chuyển Hết hạn và báo người thuê).</summary>
    Task<List<Appointment>> GetPendingPastAsync(DateTime now, CancellationToken ct);

    /// <summary>BR-33: lịch Đã xác nhận đã quá giờ hẹn 2 giờ (tracked, để chuyển Đã diễn ra).</summary>
    Task<List<Appointment>> GetConfirmedFinishedAsync(DateTime now, CancellationToken ct);
}
