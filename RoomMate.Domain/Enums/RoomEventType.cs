namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class RoomEventType
{
    public const string View = nameof(View);
    public const string PhoneReveal = nameof(PhoneReveal);
}
