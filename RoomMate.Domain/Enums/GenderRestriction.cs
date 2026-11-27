namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class GenderRestriction
{
    public const string Any = nameof(Any);
    public const string Male = nameof(Male);
    public const string Female = nameof(Female);
}
