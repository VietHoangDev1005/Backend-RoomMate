namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class DevicePlatform
{
    public const string Android = nameof(Android);
    public const string Ios = nameof(Ios);
    public const string Web = nameof(Web);
}
