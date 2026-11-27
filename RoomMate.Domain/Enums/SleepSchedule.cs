namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class SleepSchedule
{
    public const string Early = nameof(Early);
    public const string Normal = nameof(Normal);
    public const string Late = nameof(Late);
}
