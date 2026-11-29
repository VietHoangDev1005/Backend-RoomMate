using System;
using System.Collections.Generic;

namespace RoomMate.Domain.Entities;

/// <summary>
/// Hóa đơn tháng - BR-55 đến BR-58. paid_amount = tổng các khoản đã xác nhận. Dùng cột hệ thống xmin chống ghi đè đồng thời.
/// </summary>
public partial class Invoice
{
    public Guid Id { get; set; }

    public Guid TenancyId { get; set; }

    public DateOnly Period { get; set; }

    public string Status { get; set; } = null!;

    public DateTime? SentAt { get; set; }

    public DateOnly? DueDate { get; set; }

    public long TotalAmount { get; set; }

    public long PaidAmount { get; set; }

    public string? Note { get; set; }

    public Guid CreatedById { get; set; }

    public DateTime? CancelledAt { get; set; }

    /// <summary>
    /// Ngày (giờ Việt Nam) đã gửi nhắc hạn gần nhất - FR-INV-07.
    /// </summary>
    public DateOnly? LastReminderDate { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public virtual User CreatedBy { get; set; } = null!;

    public virtual ICollection<InvoiceItem> InvoiceItems { get; set; } = new List<InvoiceItem>();

    public virtual ICollection<InvoicePayment> InvoicePayments { get; set; } = new List<InvoicePayment>();

    public virtual ICollection<SharedExpense> SharedExpenses { get; set; } = new List<SharedExpense>();

    public virtual Tenancy Tenancy { get; set; } = null!;
}
