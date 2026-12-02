namespace RoomMate.Domain.Enums;

/// <summary>
/// Giá trị notifications.type (FR-NOTI-02). Client dùng type + data để mở đúng màn hình; người dùng tắt đẩy theo từng loại (FR-NOTI-03).
/// </summary>
public static class NotificationType
{
    public const string NewMessage = nameof(NewMessage);
    public const string AppointmentRequested = nameof(AppointmentRequested);
    public const string AppointmentConfirmed = nameof(AppointmentConfirmed);
    public const string AppointmentRejected = nameof(AppointmentRejected);
    public const string AppointmentCancelled = nameof(AppointmentCancelled);
    public const string AppointmentExpired = nameof(AppointmentExpired);
    public const string AppointmentCompleted = nameof(AppointmentCompleted);
    public const string AppointmentReminder = nameof(AppointmentReminder);
    public const string ListingApproved = nameof(ListingApproved);
    public const string ListingRejected = nameof(ListingRejected);
    public const string ListingSuspended = nameof(ListingSuspended);
    public const string ListingReopened = nameof(ListingReopened);
    public const string ConfirmAvailableReminder = nameof(ConfirmAvailableReminder);
    public const string ReviewReceived = nameof(ReviewReceived);
    public const string ReviewReplied = nameof(ReviewReplied);

    /// <summary>BR-82: chỉ gửi đẩy (người bị khóa không mở được app để xem trung tâm thông báo).</summary>
    public const string AccountLocked = nameof(AccountLocked);
    public const string TenancyInvitation = nameof(TenancyInvitation);
    public const string MeterReadingSubmitted = nameof(MeterReadingSubmitted);
    public const string InvoiceSent = nameof(InvoiceSent);
    public const string InvoiceReminder = nameof(InvoiceReminder);
    public const string PaymentSubmitted = nameof(PaymentSubmitted);
    public const string PaymentConfirmed = nameof(PaymentConfirmed);
    public const string PaymentRejected = nameof(PaymentRejected);
    public const string ExpenseAdded = nameof(ExpenseAdded);
    public const string ExpenseUpdated = nameof(ExpenseUpdated);
    public const string ExpenseDeleted = nameof(ExpenseDeleted);
    public const string SettlementRecorded = nameof(SettlementRecorded);
    public const string SettlementConfirmed = nameof(SettlementConfirmed);
    public const string SettlementRejected = nameof(SettlementRejected);
    public const string SettlementReminder = nameof(SettlementReminder);
    public const string DebtReminder = nameof(DebtReminder);

    // Ở ghép (FR-RM-05, FR-RM-08, BR-41).
    public const string RoommateInvitation = nameof(RoommateInvitation);
    public const string RoommateInvitationAccepted = nameof(RoommateInvitationAccepted);
    public const string RoommateMatch = nameof(RoommateMatch);
    public const string RoommateProfileExpiring = nameof(RoommateProfileExpiring);
    public const string RoommateProfileDeactivated = nameof(RoommateProfileDeactivated);

    public static readonly string[] All =
    [
        NewMessage, AppointmentRequested, AppointmentConfirmed, AppointmentRejected, AppointmentCancelled, AppointmentExpired,
        AppointmentCompleted, AppointmentReminder, ListingApproved, ListingRejected, ListingSuspended, ListingReopened,
        ConfirmAvailableReminder, ReviewReceived, ReviewReplied, AccountLocked, TenancyInvitation, MeterReadingSubmitted, InvoiceSent, InvoiceReminder,
        PaymentSubmitted, PaymentConfirmed, PaymentRejected, ExpenseAdded, ExpenseUpdated, ExpenseDeleted, SettlementRecorded,
        SettlementConfirmed, SettlementRejected, SettlementReminder, DebtReminder,
        RoommateInvitation, RoommateInvitationAccepted, RoommateMatch, RoommateProfileExpiring, RoommateProfileDeactivated,
    ];
}
