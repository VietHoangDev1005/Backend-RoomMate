using System;
using System.Collections.Generic;

namespace RoomMate.Domain.Entities;

/// <summary>
/// Đơn mua gói đẩy tin, thanh toán chuyển khoản qua SePay - FR-BOOST-02, BR-93. Giá và thời hạn chép từ cấu hình lúc tạo đơn. Dùng cột hệ thống xmin chống xử lý webhook đồng thời.
/// </summary>
public partial class BoostOrder
{
    public Guid Id { get; set; }

    /// <summary>
    /// Mã thanh toán duy nhất, ghi trong nội dung chuyển khoản.
    /// </summary>
    public string OrderCode { get; set; } = null!;

    public Guid LandlordId { get; set; }

    public Guid RoomId { get; set; }

    public string PackageCode { get; set; } = null!;

    public long Amount { get; set; }

    public short DurationDays { get; set; }

    public string Status { get; set; } = null!;

    /// <summary>
    /// Hết hạn sau 15 phút chưa nhận tiền; tiền về muộn vẫn kích hoạt nếu đúng mã và đủ tiền.
    /// </summary>
    public DateTime ExpiresAt { get; set; }

    public DateTime? PaidAt { get; set; }

    public long PaidAmount { get; set; }

    public DateTime? BoostStartsAt { get; set; }

    public DateTime? BoostEndsAt { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public virtual User Landlord { get; set; } = null!;

    public virtual ICollection<PaymentWebhookLog> PaymentWebhookLogs { get; set; } = new List<PaymentWebhookLog>();

    public virtual Room Room { get; set; } = null!;
}
