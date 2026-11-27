using System;
using System.Collections.Generic;

namespace RoomMate.Domain.Entities;

/// <summary>
/// Lịch xem phòng - BR-32, BR-33. Khung giờ 7:00-21:00 và cách hiện tại ít nhất 2 giờ kiểm tra ở service.
/// </summary>
public partial class Appointment
{
    public Guid Id { get; set; }

    public Guid RoomId { get; set; }

    public Guid TenantId { get; set; }

    public Guid LandlordId { get; set; }

    public DateTime ScheduledAt { get; set; }

    public string? Note { get; set; }

    public string Status { get; set; } = null!;

    public DateTime? ConfirmedAt { get; set; }

    public string? RejectReason { get; set; }

    public string? CancelReason { get; set; }

    public Guid? CancelledById { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public virtual User? CancelledBy { get; set; }

    public virtual User Landlord { get; set; } = null!;

    public virtual Room Room { get; set; } = null!;

    public virtual User Tenant { get; set; } = null!;
}
