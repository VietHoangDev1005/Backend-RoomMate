using System.Globalization;
using RoomMate.Domain.Enums;

namespace RoomMate.Application.Services;

/// <summary>Nội dung thông báo, chỉ tiếng Anh (dữ liệu hệ thống lưu tiếng Anh - NFR-16). Giờ hiển thị theo giờ Việt Nam.</summary>
public static class NotificationTemplates
{
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    private static readonly Dictionary<string, (string Title, string Body)> Templates = new()
    {
        [NotificationType.NewMessage] = ("{name}", "{message}"),
        [NotificationType.AppointmentRequested] = ("New viewing request", "{name} wants to view \"{room}\" at {time}."),
        [NotificationType.AppointmentConfirmed] = ("Viewing confirmed", "The landlord confirmed your viewing of \"{room}\" at {time}."),
        [NotificationType.AppointmentRejected] = ("Viewing declined", "Your viewing of \"{room}\" at {time} was declined: {reason}"),
        [NotificationType.AppointmentCancelled] = ("Viewing cancelled", "{name} cancelled the viewing of \"{room}\" at {time}: {reason}"),
        [NotificationType.AppointmentExpired] = ("Viewing request expired", "Your viewing of \"{room}\" at {time} was not confirmed in time."),
        [NotificationType.AppointmentCompleted] = ("How was the room?", "Review \"{room}\" to help other tenants."),
        [NotificationType.AppointmentReminder] = ("Viewing coming up", "Your viewing of \"{room}\" is at {time}."),
        [NotificationType.ListingApproved] = ("Listing approved", "\"{room}\" is now visible to tenants."),
        [NotificationType.ListingRejected] = ("Listing rejected", "\"{room}\" was not approved: {reason}. Edit it to resubmit."),
        [NotificationType.MeterReadingSubmitted] = ("New meter reading", "\"{room}\" sent the {period} meter reading for you to confirm."),
        [NotificationType.InvoiceSent] = ("New invoice", "The {period} invoice for \"{room}\" is {amount} VND, due {due}."),
        [NotificationType.InvoiceReminder] = ("Payment reminder", "The {period} invoice for \"{room}\" has {amount} VND left, due {due}."),
        [NotificationType.PaymentSubmitted] = ("Payment reported", "\"{room}\" reported a {amount} VND transfer for the {period} invoice."),
        [NotificationType.PaymentConfirmed] = ("Payment confirmed", "The landlord received {amount} VND for the {period} invoice of \"{room}\"."),
        [NotificationType.PaymentRejected] = ("Payment not confirmed", "The landlord did not receive {amount} VND for the {period} invoice of \"{room}\"."),
        [NotificationType.ExpenseAdded] = ("New shared expense", "{name} added \"{title}\" ({total} VND). Your share is {amount} VND."),
        [NotificationType.ExpenseUpdated] = ("Shared expense updated", "{name} updated \"{title}\". Your share is now {amount} VND."),
        [NotificationType.ExpenseDeleted] = ("Shared expense deleted", "{name} deleted \"{title}\"."),
        [NotificationType.SettlementRecorded] = ("Payment to confirm", "{name} says they paid you {amount} VND. Please confirm you received it."),
        [NotificationType.SettlementConfirmed] = ("Payment confirmed", "{name} confirmed receiving your {amount} VND payment."),
        [NotificationType.SettlementRejected] = ("Payment not confirmed", "{name} has not received your {amount} VND payment."),
        [NotificationType.SettlementReminder] = ("Please confirm a payment", "{name} is waiting for you to confirm a {amount} VND payment."),
        [NotificationType.DebtReminder] = ("Payment reminder", "{name} reminds you to pay {amount} VND for shared expenses in \"{room}\"."),
        [NotificationType.TenancyInvitation] = ("Room invitation", "{name} invited you to join \"{room}\"."),
        [NotificationType.AccountLocked] = ("Account locked", "Your account has been locked: {reason}"),
        [NotificationType.ListingSuspended] = ("Listing suspended", "\"{room}\" has been suspended: {reason}"),
        [NotificationType.ListingReopened] = ("Listing reopened", "\"{room}\" has been reopened."),
        [NotificationType.ConfirmAvailableReminder] = ("Is the room still available?", "Confirm \"{room}\" is still available to keep the listing visible."),
        [NotificationType.ReviewReceived] = ("New review", "{name} rated \"{room}\" {rating} stars."),
        [NotificationType.ReviewReplied] = ("The landlord replied", "The landlord replied to your review of \"{room}\"."),
        [NotificationType.RoommateInvitation] = ("Roommate invitation", "{name} wants to be your roommate."),
        [NotificationType.RoommateInvitationAccepted] = ("Invitation accepted", "{name} accepted your roommate invitation."),
        // {matches}: "1 new roommate profile matches" hoặc "3 new roommate profiles match" (đúng số ít, số nhiều).
        [NotificationType.RoommateMatch] = ("New roommate matches", "{matches} you 80% or more."),
        [NotificationType.RoommateProfileExpiring] = ("Roommate profile turning off",
            "Your roommate profile will be turned off in 3 days. Update it to keep it visible."),
        [NotificationType.RoommateProfileDeactivated] = ("Roommate profile turned off",
            "Your roommate profile was turned off after 60 days without updates."),
    };

    /// <summary>Tiêu đề và nội dung đã chèn giá trị; "time" là thời điểm UTC dạng ISO 8601.</summary>
    public static (string Title, string Body) Render(string type, IReadOnlyDictionary<string, string> args)
    {
        var t = Templates[type];
        return (Fill(t.Title), Fill(t.Body));

        string Fill(string text)
        {
            foreach (var (key, value) in args)
                text = text.Replace("{" + key + "}", key == "time" ? FormatTime(value) : value);
            return text.Length > 1000 ? text[..1000] : text;
        }
    }

    private static string FormatTime(string utc) =>
        DateTime.TryParse(utc, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at)
            ? (at + VietnamOffset).ToString("HH:mm, MMM d", CultureInfo.GetCultureInfo("en-US"))
            : utc;
}
