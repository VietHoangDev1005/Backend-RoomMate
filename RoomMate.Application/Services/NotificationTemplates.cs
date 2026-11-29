using System.Globalization;
using RoomMate.Domain.Enums;

namespace RoomMate.Application.Services;

/// <summary>Nội dung thông báo theo ngôn ngữ người nhận (NFR-16). Giờ hiển thị theo giờ Việt Nam.</summary>
public static class NotificationTemplates
{
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    private static readonly Dictionary<string, (string ViTitle, string ViBody, string EnTitle, string EnBody)> Templates = new()
    {
        [NotificationType.NewMessage] = ("{name}", "{message}", "{name}", "{message}"),
        [NotificationType.AppointmentRequested] = ("Lịch xem phòng mới", "{name} muốn xem \"{room}\" lúc {time}.",
            "New viewing request", "{name} wants to view \"{room}\" at {time}."),
        [NotificationType.AppointmentConfirmed] = ("Lịch xem phòng đã được xác nhận", "Chủ trọ đã xác nhận lịch xem \"{room}\" lúc {time}.",
            "Viewing confirmed", "The landlord confirmed your viewing of \"{room}\" at {time}."),
        [NotificationType.AppointmentRejected] = ("Lịch xem phòng bị từ chối", "Lịch xem \"{room}\" lúc {time} bị từ chối: {reason}",
            "Viewing declined", "Your viewing of \"{room}\" at {time} was declined: {reason}"),
        [NotificationType.AppointmentCancelled] = ("Lịch xem phòng đã bị hủy", "{name} đã hủy lịch xem \"{room}\" lúc {time}: {reason}",
            "Viewing cancelled", "{name} cancelled the viewing of \"{room}\" at {time}: {reason}"),
        [NotificationType.AppointmentExpired] = ("Lịch xem phòng đã hết hạn", "Lịch xem \"{room}\" lúc {time} chưa được xác nhận nên đã hết hạn.",
            "Viewing request expired", "Your viewing of \"{room}\" at {time} was not confirmed in time."),
        [NotificationType.AppointmentCompleted] = ("Bạn thấy phòng thế nào?", "Hãy đánh giá \"{room}\" để giúp người thuê khác.",
            "How was the room?", "Review \"{room}\" to help other tenants."),
        [NotificationType.AppointmentReminder] = ("Sắp đến giờ xem phòng", "Lịch xem \"{room}\" lúc {time}.",
            "Viewing coming up", "Your viewing of \"{room}\" is at {time}."),
        [NotificationType.ListingApproved] = ("Tin đã được duyệt", "\"{room}\" đã hiển thị với người thuê.",
            "Listing approved", "\"{room}\" is now visible to tenants."),
        [NotificationType.ListingRejected] = ("Tin bị từ chối", "\"{room}\" chưa được duyệt: {reason}. Sửa tin để gửi duyệt lại.",
            "Listing rejected", "\"{room}\" was not approved: {reason}. Edit it to resubmit."),
        [NotificationType.MeterReadingSubmitted] = ("Chỉ số điện nước mới", "\"{room}\" đã gửi chỉ số kỳ {period}, chờ bạn xác nhận.",
            "New meter reading", "\"{room}\" sent the {period} meter reading for you to confirm."),
        [NotificationType.InvoiceSent] = ("Hóa đơn mới", "Hóa đơn kỳ {period} của \"{room}\": {amount} đ, hạn {due}.",
            "New invoice", "The {period} invoice for \"{room}\" is {amount} VND, due {due}."),
        [NotificationType.InvoiceReminder] = ("Nhắc thanh toán", "Hóa đơn kỳ {period} của \"{room}\" còn {amount} đ, hạn {due}.",
            "Payment reminder", "The {period} invoice for \"{room}\" has {amount} VND left, due {due}."),
        [NotificationType.PaymentSubmitted] = ("Người thuê báo đã chuyển khoản", "\"{room}\" báo đã chuyển {amount} đ cho hóa đơn kỳ {period}.",
            "Payment reported", "\"{room}\" reported a {amount} VND transfer for the {period} invoice."),
        [NotificationType.PaymentConfirmed] = ("Đã xác nhận thanh toán", "Chủ trọ đã nhận {amount} đ cho hóa đơn kỳ {period} của \"{room}\".",
            "Payment confirmed", "The landlord received {amount} VND for the {period} invoice of \"{room}\"."),
        [NotificationType.PaymentRejected] = ("Thanh toán chưa được xác nhận", "Chủ trọ chưa nhận được {amount} đ cho hóa đơn kỳ {period} của \"{room}\".",
            "Payment not confirmed", "The landlord did not receive {amount} VND for the {period} invoice of \"{room}\"."),
        [NotificationType.TenancyInvitation] = ("Lời mời vào phòng", "{name} mời bạn vào phòng \"{room}\".",
            "Room invitation", "{name} invited you to join \"{room}\"."),
        [NotificationType.AccountLocked] = ("Tài khoản bị khóa", "Tài khoản của bạn đã bị khóa: {reason}",
            "Account locked", "Your account has been locked: {reason}"),
        [NotificationType.ListingSuspended] = ("Tin bị tạm ẩn", "\"{room}\" đã bị tạm ẩn: {reason}",
            "Listing suspended", "\"{room}\" has been suspended: {reason}"),
        [NotificationType.ListingReopened] = ("Tin được mở lại", "\"{room}\" đã được mở lại.",
            "Listing reopened", "\"{room}\" has been reopened."),
        [NotificationType.ConfirmAvailableReminder] = ("Phòng còn trống không?", "Xác nhận \"{room}\" còn trống để tin tiếp tục hiển thị.",
            "Is the room still available?", "Confirm \"{room}\" is still available to keep the listing visible."),
        [NotificationType.ReviewReceived] = ("Đánh giá mới", "{name} đánh giá \"{room}\" {rating} sao.",
            "New review", "{name} rated \"{room}\" {rating} stars."),
        [NotificationType.ReviewReplied] = ("Chủ trọ đã trả lời", "Chủ trọ đã trả lời đánh giá của bạn về \"{room}\".",
            "The landlord replied", "The landlord replied to your review of \"{room}\"."),
    };

    /// <summary>Tiêu đề và nội dung đã chèn giá trị; "time" là thời điểm UTC dạng ISO 8601.</summary>
    public static bool Has(string type) => Templates.ContainsKey(type);

    public static (string Title, string Body) Render(string type, string language, IReadOnlyDictionary<string, string> args)
    {
        var t = Templates[type];
        var english = language == AppLanguage.En;
        return (Fill(english ? t.EnTitle : t.ViTitle), Fill(english ? t.EnBody : t.ViBody));

        string Fill(string text)
        {
            foreach (var (key, value) in args)
                text = text.Replace("{" + key + "}", key == "time" ? FormatTime(value, english) : value);
            return text.Length > 1000 ? text[..1000] : text;
        }
    }

    private static string FormatTime(string utc, bool english) =>
        DateTime.TryParse(utc, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at)
            ? (at + VietnamOffset).ToString(english ? "HH:mm, MMM d" : "HH:mm 'ngày' dd/MM", english ? CultureInfo.GetCultureInfo("en-US") : CultureInfo.InvariantCulture)
            : utc;
}
