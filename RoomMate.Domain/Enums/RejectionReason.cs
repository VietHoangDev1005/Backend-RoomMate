namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class RejectionReason
{
    public const string WrongPhotos = nameof(WrongPhotos);
    public const string WrongInformation = nameof(WrongInformation);
    public const string Violation = nameof(Violation);
    public const string Duplicate = nameof(Duplicate);
    public const string Other = nameof(Other);
}
