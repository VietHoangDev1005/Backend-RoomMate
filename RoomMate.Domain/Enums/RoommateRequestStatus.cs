namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class RoommateRequestStatus
{
    public const string Pending = nameof(Pending);
    public const string Accepted = nameof(Accepted);
    public const string Declined = nameof(Declined);
    public const string Cancelled = nameof(Cancelled);
    public const string Expired = nameof(Expired);
}
