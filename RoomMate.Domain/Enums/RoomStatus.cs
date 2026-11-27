namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class RoomStatus
{
    public const string Available = nameof(Available);
    public const string AvailableSoon = nameof(AvailableSoon);
    public const string Rented = nameof(Rented);
    public const string Hidden = nameof(Hidden);
}
