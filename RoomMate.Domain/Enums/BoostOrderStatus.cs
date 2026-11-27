namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class BoostOrderStatus
{
    public const string Pending = nameof(Pending);
    public const string Paid = nameof(Paid);
    public const string Expired = nameof(Expired);
    public const string Underpaid = nameof(Underpaid);
}
