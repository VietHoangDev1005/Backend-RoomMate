namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class ExpenseKind
{
    public const string Expense = nameof(Expense);
    public const string Settlement = nameof(Settlement);
}
