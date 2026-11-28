using System;
using System.Collections.Generic;

namespace RoomMate.Domain.Entities;

/// <summary>
/// Lượt thuê. room_id null = phòng tự quản (BR-59). Tiền thuê, tiền cọc chép từ phòng lúc tạo (BR-52). Chuyển sang Ended thì trigger tự cho mọi thành viên rời phòng.
/// </summary>
public partial class Tenancy
{
    public Guid Id { get; set; }

    public Guid? RoomId { get; set; }

    public Guid? LandlordId { get; set; }

    public Guid CreatedById { get; set; }

    public string DisplayName { get; set; } = null!;

    public string? AddressText { get; set; }

    public DateOnly StartDate { get; set; }

    public DateOnly? EndDate { get; set; }

    public long MonthlyRent { get; set; }

    public long Deposit { get; set; }

    public short BillingDay { get; set; }

    public short PaymentDueDays { get; set; }

    /// <summary>
    /// Mã mời 6 ký tự, hiệu lực 48 giờ - BR-51.
    /// </summary>
    public string? InviteCode { get; set; }

    public DateTime? InviteCodeExpiresAt { get; set; }

    public string Status { get; set; } = null!;

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public virtual Conversation? Conversation { get; set; }

    public virtual User CreatedBy { get; set; } = null!;

    public virtual ICollection<Invoice> Invoices { get; set; } = new List<Invoice>();

    public virtual User? Landlord { get; set; }

    public virtual ICollection<MeterReading> MeterReadings { get; set; } = new List<MeterReading>();

    public virtual Room? Room { get; set; }

    public virtual ICollection<RoommateProfile> RoommateProfiles { get; set; } = new List<RoommateProfile>();

    public virtual ICollection<SharedExpense> SharedExpenses { get; set; } = new List<SharedExpense>();

    public virtual ICollection<TenancyMember> TenancyMembers { get; set; } = new List<TenancyMember>();
}
