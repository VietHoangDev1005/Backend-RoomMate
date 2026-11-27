namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class GuestFrequency
{
    public const string Rarely = nameof(Rarely);
    public const string Sometimes = nameof(Sometimes);
    public const string Often = nameof(Often);
}
