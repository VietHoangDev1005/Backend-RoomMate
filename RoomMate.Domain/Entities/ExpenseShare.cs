using System;
using System.Collections.Generic;

namespace RoomMate.Domain.Entities;

/// <summary>
/// Phần phải chịu của từng thành viên, đã làm tròn xuống 1.000 đ (BR-62).
/// </summary>
public partial class ExpenseShare
{
    public Guid ExpenseId { get; set; }

    public Guid MemberId { get; set; }

    public long Amount { get; set; }

    public decimal? Percentage { get; set; }

    public short? DaysStayed { get; set; }

    public virtual SharedExpense Expense { get; set; } = null!;

    public virtual TenancyMember Member { get; set; } = null!;
}
