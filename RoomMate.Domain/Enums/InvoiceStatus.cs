namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class InvoiceStatus
{
    public const string Draft = nameof(Draft);
    public const string Sent = nameof(Sent);
    public const string PartiallyPaid = nameof(PartiallyPaid);
    public const string Paid = nameof(Paid);
    public const string Overdue = nameof(Overdue);
    public const string Cancelled = nameof(Cancelled);
}
