namespace RoomMate.Domain.DTO.ResponseModel;

public record PersonSummary(Guid Id, string FullName, string? AvatarUrl);

/// <summary>Lịch xem phòng nhìn từ người thuê hoặc chủ trọ. CancelledById cho biết bên nào đã hủy.</summary>
public record AppointmentResponse(
    Guid Id,
    Guid RoomId,
    string RoomTitle,
    string? RoomCoverImageUrl,
    string PropertyName,
    string AddressLine,
    string WardName,
    string ProvinceName,
    PersonSummary Tenant,
    PersonSummary Landlord,
    DateTime ScheduledAt,
    string? Note,
    string Status,
    DateTime? ConfirmedAt,
    string? RejectReason,
    string? CancelReason,
    Guid? CancelledById,
    DateTime CreatedAt,
    DateTime UpdatedAt);
