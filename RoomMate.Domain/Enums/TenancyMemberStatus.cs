namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class TenancyMemberStatus
{
    public const string Invited = nameof(Invited);
    public const string Active = nameof(Active);
    public const string Left = nameof(Left);
}
