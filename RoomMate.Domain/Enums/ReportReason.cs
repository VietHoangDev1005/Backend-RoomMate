namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class ReportReason
{
    public const string FakeOrScam = nameof(FakeOrScam);
    public const string WrongInformation = nameof(WrongInformation);
    public const string AlreadyRented = nameof(AlreadyRented);
    public const string Inappropriate = nameof(Inappropriate);
    public const string Other = nameof(Other);
}
