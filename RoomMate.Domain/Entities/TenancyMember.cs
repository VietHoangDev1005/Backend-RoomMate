using System;
using System.Collections.Generic;

namespace RoomMate.Domain.Entities;

/// <summary>
/// Thành viên phòng - BR-51. Invited: lời mời bằng email/số điện thoại đang chờ. Active với user_id null: thành viên tạm chưa có tài khoản; gộp tài khoản bằng cách gán user_id (đặt invite_email/invite_phone trên chính dòng đó để mời người ấy).
/// </summary>
public partial class TenancyMember
{
    public Guid Id { get; set; }

    public Guid TenancyId { get; set; }

    public Guid? UserId { get; set; }

    public string DisplayName { get; set; } = null!;

    public string? Phone { get; set; }

    public bool IsRepresentative { get; set; }

    public string Status { get; set; } = null!;

    public string? InviteEmail { get; set; }

    public string? InvitePhone { get; set; }

    public Guid? InvitedById { get; set; }

    public DateTime? InviteExpiresAt { get; set; }

    public DateOnly? JoinedAt { get; set; }

    public DateOnly? LeftAt { get; set; }

    public long? LastReadMessageId { get; set; }

    public DateTime CreatedAt { get; set; }

    public virtual ICollection<ExpenseShare> ExpenseShares { get; set; } = new List<ExpenseShare>();

    public virtual User? InvitedBy { get; set; }

    public virtual ICollection<InvoicePayment> InvoicePayments { get; set; } = new List<InvoicePayment>();

    public virtual ICollection<SharedExpense> SharedExpenses { get; set; } = new List<SharedExpense>();

    public virtual Tenancy Tenancy { get; set; } = null!;

    public virtual User? User { get; set; }
}
