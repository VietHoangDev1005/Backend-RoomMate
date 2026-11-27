namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class ReportTargetType
{
    public const string Room = nameof(Room);
    public const string User = nameof(User);
    public const string Review = nameof(Review);
    public const string Message = nameof(Message);
    public const string RoommateProfile = nameof(RoommateProfile);
    public const string Conversation = nameof(Conversation);
}
