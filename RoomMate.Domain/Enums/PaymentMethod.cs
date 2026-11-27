namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class PaymentMethod
{
    public const string BankTransfer = nameof(BankTransfer);
    public const string Cash = nameof(Cash);
}
