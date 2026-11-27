namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class WebhookProcessResult
{
    public const string Matched = nameof(Matched);
    public const string LatePayment = nameof(LatePayment);
    public const string Underpaid = nameof(Underpaid);
    public const string NoMatchingOrder = nameof(NoMatchingOrder);
    public const string Ignored = nameof(Ignored);
}
