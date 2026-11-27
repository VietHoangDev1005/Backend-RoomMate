namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class SplitType
{
    public const string Equal = nameof(Equal);
    public const string Exact = nameof(Exact);
    public const string Percentage = nameof(Percentage);
    public const string ByDays = nameof(ByDays);
}
