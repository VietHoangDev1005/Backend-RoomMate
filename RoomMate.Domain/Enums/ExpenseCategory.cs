namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class ExpenseCategory
{
    public const string Invoice = nameof(Invoice);
    public const string Groceries = nameof(Groceries);
    public const string Utilities = nameof(Utilities);
    public const string Household = nameof(Household);
    public const string Other = nameof(Other);
}
