namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class AppointmentStatus
{
    public const string Pending = nameof(Pending);
    public const string Confirmed = nameof(Confirmed);
    public const string Rejected = nameof(Rejected);
    public const string Cancelled = nameof(Cancelled);
    public const string Expired = nameof(Expired);
    public const string Completed = nameof(Completed);
}
