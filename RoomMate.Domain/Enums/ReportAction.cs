namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class ReportAction
{
    public const string None = nameof(None);
    public const string HideContent = nameof(HideContent);
    public const string LockUser = nameof(LockUser);
}
