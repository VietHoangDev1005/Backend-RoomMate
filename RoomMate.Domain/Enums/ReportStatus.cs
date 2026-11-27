namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class ReportStatus
{
    public const string Open = nameof(Open);
    public const string Dismissed = nameof(Dismissed);
    public const string ActionTaken = nameof(ActionTaken);
}
