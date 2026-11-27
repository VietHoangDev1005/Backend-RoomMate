using System;
using System.Collections.Generic;

namespace RoomMate.Domain.Entities;

/// <summary>
/// Phiên đăng nhập của từng thiết bị: refresh token 30 ngày, xoay vòng mỗi lần dùng (BR-06), kèm token FCM để gửi thông báo đẩy.
/// </summary>
public partial class RefreshToken
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public string TokenHash { get; set; } = null!;

    public DateTime ExpiresAt { get; set; }

    public DateTime? RevokedAt { get; set; }

    public Guid? ReplacedByTokenId { get; set; }

    public string? DeviceInfo { get; set; }

    public string? CreatedByIp { get; set; }

    /// <summary>
    /// Khi xoay vòng token phải chép fcm_token sang dòng mới. Chỉ gửi đẩy tới dòng chưa thu hồi và chưa hết hạn.
    /// </summary>
    public string? FcmToken { get; set; }

    public string? Platform { get; set; }

    public DateTime CreatedAt { get; set; }

    public virtual User User { get; set; } = null!;
}
