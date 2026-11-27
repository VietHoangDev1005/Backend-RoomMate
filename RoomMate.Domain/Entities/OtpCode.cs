using System;
using System.Collections.Generic;

namespace RoomMate.Domain.Entities;

/// <summary>
/// Mỗi dòng là một lần gửi OTP qua email. Mã 6 số, lưu dạng băm, hiệu lực 1 phút; chỉ mã mới nhất có hiệu lực. Gửi lại cách nhau tối thiểu 60 giây.
/// </summary>
public partial class OtpCode
{
    public Guid Id { get; set; }

    public string Email { get; set; } = null!;

    /// <summary>
    /// SET NULL khi tài khoản bị xóa: dòng OTP phải còn để đếm số lần gửi và giữ mốc khóa 24 giờ.
    /// </summary>
    public Guid? UserId { get; set; }

    public string Purpose { get; set; } = null!;

    public string CodeHash { get; set; } = null!;

    public DateTime ExpiresAt { get; set; }

    /// <summary>
    /// Nhập sai mã này 5 lần thì mã hết hiệu lực, phải gửi lại.
    /// </summary>
    public int FailedAttempts { get; set; }

    public DateTime? ConsumedAt { get; set; }

    /// <summary>
    /// Gửi 5 lần mà chưa xác minh: email bị khóa gửi OTP 24 giờ tính từ mốc này (đăng ký: bản ghi chưa xác minh bị xóa). Job dọn OTP xóa dòng có coalesce(locked_at, created_at) quá 24 giờ.
    /// </summary>
    public DateTime? LockedAt { get; set; }

    public string? RequestIp { get; set; }

    public DateTime CreatedAt { get; set; }

    public virtual User? User { get; set; }
}
