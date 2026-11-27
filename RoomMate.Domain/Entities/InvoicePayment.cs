using System;
using System.Collections.Generic;

namespace RoomMate.Domain.Entities;

/// <summary>
/// Khoản thanh toán; &quot;Tôi đã chuyển khoản&quot; tạo dòng Pending, chỉ tính khi chủ trọ xác nhận - BR-58.
/// </summary>
public partial class InvoicePayment
{
    public Guid Id { get; set; }

    public Guid InvoiceId { get; set; }

    public Guid? PayerMemberId { get; set; }

    public long Amount { get; set; }

    public string Method { get; set; } = null!;

    public string? ProofImageUrl { get; set; }

    public string Status { get; set; } = null!;

    public Guid? ConfirmedById { get; set; }

    public DateTime? ConfirmedAt { get; set; }

    public DateTime CreatedAt { get; set; }

    public virtual User? ConfirmedBy { get; set; }

    public virtual Invoice Invoice { get; set; } = null!;

    public virtual TenancyMember? PayerMember { get; set; }
}
