using System;
using System.Collections.Generic;

namespace RoomMate.Domain.Entities;

/// <summary>
/// Tài khoản (BR-01 đến BR-09). Có luôn tài khoản nhận tiền để sinh VietQR (FR-AUTH-07, BR-58).
/// </summary>
public partial class User
{
    public Guid Id { get; set; }

    public string Role { get; set; } = null!;

    /// <summary>
    /// Duy nhất trong các tài khoản chưa xóa, không phân biệt hoa thường. Xóa tài khoản thì 24 giờ sau mới đăng ký lại được (kiểm tra ở service).
    /// </summary>
    public string Email { get; set; } = null!;

    /// <summary>
    /// Di động Việt Nam theo E.164 (+84...), không xác minh OTP - BR-02.
    /// </summary>
    public string? Phone { get; set; }

    public string PasswordHash { get; set; } = null!;

    public string FullName { get; set; } = null!;

    public string? AvatarUrl { get; set; }

    public string? Gender { get; set; }

    public DateOnly? DateOfBirth { get; set; }

    public Guid? CampusId { get; set; }

    public string? BankBin { get; set; }

    public string? BankName { get; set; }

    public string? BankAccountNumber { get; set; }

    public string? BankAccountName { get; set; }

    public DateTime TermsAcceptedAt { get; set; }

    /// <summary>
    /// false đến khi nhập đúng OTP đăng ký; tài khoản false quá 12 giờ bị job xóa hẳn - BR-09.
    /// </summary>
    public bool IsVerified { get; set; }

    public DateTime? VerifiedAt { get; set; }

    public string Status { get; set; } = null!;

    public string? LockReason { get; set; }

    public DateTime? LockedAt { get; set; }

    /// <summary>
    /// Đăng nhập sai liên tiếp; đủ 5 lần thì khóa đăng nhập 15 phút (login_locked_until) - BR-05.
    /// </summary>
    public int FailedLoginCount { get; set; }

    public DateTime? LoginLockedUntil { get; set; }

    public DateTime? LastLoginAt { get; set; }

    /// <summary>
    /// Các loại thông báo đẩy người dùng đã tắt (FR-NOTI-03); thông báo trong app vẫn lưu.
    /// </summary>
    public List<string> MutedPushTypes { get; set; } = null!;

    /// <summary>
    /// Mã người dùng Google (claim sub của ID token) - FR-AUTH-10.
    /// </summary>
    public string? GoogleId { get; set; }

    /// <summary>
    /// Mã người dùng Facebook của app (user_id trong debug_token) - FR-AUTH-10.
    /// </summary>
    public string? FacebookId { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public DateTime? DeletedAt { get; set; }

    public virtual ICollection<Appointment> AppointmentCancelledBies { get; set; } = new List<Appointment>();

    public virtual ICollection<Appointment> AppointmentLandlords { get; set; } = new List<Appointment>();

    public virtual ICollection<Appointment> AppointmentTenants { get; set; } = new List<Appointment>();

    public virtual ICollection<AuditLog> AuditLogs { get; set; } = new List<AuditLog>();

    public virtual ICollection<BoostOrder> BoostOrders { get; set; } = new List<BoostOrder>();

    public virtual Campus? Campus { get; set; }

    public virtual ICollection<Conversation> ConversationUserAs { get; set; } = new List<Conversation>();

    public virtual ICollection<Conversation> ConversationUserBs { get; set; } = new List<Conversation>();

    public virtual ICollection<ExternalLog> ExternalLogs { get; set; } = new List<ExternalLog>();

    public virtual ICollection<Favorite> Favorites { get; set; } = new List<Favorite>();

    public virtual ICollection<InvoicePayment> InvoicePayments { get; set; } = new List<InvoicePayment>();

    public virtual ICollection<Invoice> Invoices { get; set; } = new List<Invoice>();

    public virtual ICollection<Message> Messages { get; set; } = new List<Message>();

    public virtual ICollection<MeterReading> MeterReadingConfirmedBies { get; set; } = new List<MeterReading>();

    public virtual ICollection<MeterReading> MeterReadingSubmittedBies { get; set; } = new List<MeterReading>();

    public virtual ICollection<Notification> Notifications { get; set; } = new List<Notification>();

    public virtual ICollection<Property> Properties { get; set; } = new List<Property>();

    public virtual ICollection<RefreshToken> RefreshTokens { get; set; } = new List<RefreshToken>();

    public virtual ICollection<Report> ReportHandledBies { get; set; } = new List<Report>();

    public virtual ICollection<Report> ReportReporters { get; set; } = new List<Report>();

    public virtual ICollection<Review> Reviews { get; set; } = new List<Review>();

    public virtual RoommateProfile? RoommateProfile { get; set; }

    public virtual ICollection<Room> Rooms { get; set; } = new List<Room>();

    public virtual ICollection<SharedExpense> SharedExpenses { get; set; } = new List<SharedExpense>();

    public virtual ICollection<Tenancy> TenancyCreatedBies { get; set; } = new List<Tenancy>();

    public virtual ICollection<Tenancy> TenancyLandlords { get; set; } = new List<Tenancy>();

    public virtual ICollection<TenancyMember> TenancyMemberInvitedBies { get; set; } = new List<TenancyMember>();

    public virtual ICollection<TenancyMember> TenancyMemberUsers { get; set; } = new List<TenancyMember>();

    public virtual ICollection<UserBlock> UserBlockBlockeds { get; set; } = new List<UserBlock>();

    public virtual ICollection<UserBlock> UserBlockBlockers { get; set; } = new List<UserBlock>();
}
