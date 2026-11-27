using System;
using System.Collections.Generic;

namespace RoomMate.Domain.Entities;

/// <summary>
/// Expense: chi tiêu chung hoặc chia hóa đơn tiền phòng (BR-60 đến BR-63). Settlement: một thành viên trả nợ cho thành viên khác (BR-65), có đúng một dòng expense_shares là người nhận. Số dư (BR-64) = tổng amount mình là người trả - tổng phần mình chịu, chỉ tính dòng Confirmed chưa xóa. Lịch sử sửa/xóa ghi vào audit_logs (BR-66).
/// </summary>
public partial class SharedExpense
{
    public Guid Id { get; set; }

    public Guid TenancyId { get; set; }

    public string Kind { get; set; } = null!;

    public string? Title { get; set; }

    public string? Category { get; set; }

    public long Amount { get; set; }

    public Guid PaidByMemberId { get; set; }

    public DateOnly ExpenseDate { get; set; }

    public string? SplitType { get; set; }

    public Guid? InvoiceId { get; set; }

    public string? ReceiptUrl { get; set; }

    public string? Note { get; set; }

    public string Status { get; set; } = null!;

    public DateTime? ConfirmedAt { get; set; }

    public DateTime? LastRemindedAt { get; set; }

    public Guid CreatedById { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public DateTime? DeletedAt { get; set; }

    public virtual User CreatedBy { get; set; } = null!;

    public virtual ICollection<ExpenseShare> ExpenseShares { get; set; } = new List<ExpenseShare>();

    public virtual Invoice? Invoice { get; set; }

    public virtual TenancyMember PaidByMember { get; set; } = null!;

    public virtual Tenancy Tenancy { get; set; } = null!;
}
