namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class WardKind
{
    public const string Ward = nameof(Ward);
    public const string Commune = nameof(Commune);
    public const string SpecialZone = nameof(SpecialZone);
}
