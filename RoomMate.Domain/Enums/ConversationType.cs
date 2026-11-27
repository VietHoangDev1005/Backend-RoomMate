namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class ConversationType
{
    public const string RoomInquiry = nameof(RoomInquiry);
    public const string Roommate = nameof(Roommate);
    public const string Household = nameof(Household);
}
