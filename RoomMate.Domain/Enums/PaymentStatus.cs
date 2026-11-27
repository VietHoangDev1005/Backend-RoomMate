namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class PaymentStatus
{
    public const string Pending = nameof(Pending);
    public const string Confirmed = nameof(Confirmed);
    public const string Rejected = nameof(Rejected);
}
