namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class ApprovalStatus
{
    public const string PendingReview = nameof(PendingReview);
    public const string Approved = nameof(Approved);
    public const string Rejected = nameof(Rejected);
    public const string Suspended = nameof(Suspended);
}
