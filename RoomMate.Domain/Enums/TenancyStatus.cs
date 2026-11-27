namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class TenancyStatus
{
    public const string Active = nameof(Active);
    public const string Ended = nameof(Ended);
}
