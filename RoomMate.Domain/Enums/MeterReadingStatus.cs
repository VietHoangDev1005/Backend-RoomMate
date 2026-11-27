namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class MeterReadingStatus
{
    public const string PendingConfirmation = nameof(PendingConfirmation);
    public const string Confirmed = nameof(Confirmed);
}
