using System;
using System.Collections.Generic;

namespace RoomMate.Domain.Entities;

/// <summary>
/// Phòng, đồng thời là một tin đăng. Không có trạng thái Nháp: bản nháp nằm ở client, phòng chỉ được tạo khi gửi duyệt nên mọi CHECK của BR-12 áp dụng ngay.
/// </summary>
public partial class Room
{
    public Guid Id { get; set; }

    public Guid PropertyId { get; set; }

    public string Title { get; set; } = null!;

    public string? RoomCode { get; set; }

    public string RoomType { get; set; } = null!;

    public decimal AreaM2 { get; set; }

    public short? Floor { get; set; }

    public short MaxOccupants { get; set; }

    public string GenderRestriction { get; set; } = null!;

    public long MonthlyRent { get; set; }

    public long Deposit { get; set; }

    public string Description { get; set; } = null!;

    /// <summary>
    /// Mảng JSON [{&quot;publicId&quot;: &quot;...&quot;, &quot;url&quot;: &quot;...&quot;}] theo thứ tự hiển thị; phần tử đầu tiên là ảnh bìa. 3-15 ảnh - BR-12.
    /// </summary>
    public string Images { get; set; } = null!;

    /// <summary>
    /// Id trong bảng amenities (không có khóa ngoại; amenities chỉ ẩn, không xóa).
    /// </summary>
    public List<int> AmenityIds { get; set; } = null!;

    public string Status { get; set; } = null!;

    public DateOnly? AvailableFrom { get; set; }

    public string ApprovalStatus { get; set; } = null!;

    public List<string> RejectionReasons { get; set; } = null!;

    public string? RejectionNote { get; set; }

    public DateTime SubmittedAt { get; set; }

    public DateTime? ReviewedAt { get; set; }

    public Guid? ReviewedById { get; set; }

    /// <summary>
    /// Bản đã duyệt gần nhất (JSON) để Admin so sánh khi tin bị sửa - FR-ADM-04.
    /// </summary>
    public string? ApprovedSnapshot { get; set; }

    /// <summary>
    /// Lần cuối chủ trọ cập nhật hoặc xác nhận còn trống; nhắc sau 30 ngày, ẩn sau 45 ngày - BR-15.
    /// </summary>
    public DateTime LastConfirmedAt { get; set; }

    /// <summary>
    /// Điểm trung bình các đánh giá đang hiển thị (cache để sắp xếp) - BR-35.
    /// </summary>
    public decimal RatingAverage { get; set; }

    public int RatingCount { get; set; }

    /// <summary>
    /// Thời điểm bắt đầu đẩy gần nhất (xếp thứ tự tin nổi bật); mua thêm khi đang đẩy thì chỉ cộng boost_ends_at - BR-91, BR-92.
    /// </summary>
    public DateTime? BoostStartedAt { get; set; }

    public DateTime? BoostEndsAt { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public DateTime? DeletedAt { get; set; }

    public virtual ICollection<Appointment> Appointments { get; set; } = new List<Appointment>();

    public virtual ICollection<BoostOrder> BoostOrders { get; set; } = new List<BoostOrder>();

    public virtual ICollection<Conversation> Conversations { get; set; } = new List<Conversation>();

    public virtual ICollection<Favorite> Favorites { get; set; } = new List<Favorite>();

    public virtual Property Property { get; set; } = null!;

    public virtual User? ReviewedBy { get; set; }

    public virtual ICollection<Review> Reviews { get; set; } = new List<Review>();

    public virtual ICollection<RoomEvent> RoomEvents { get; set; } = new List<RoomEvent>();

    public virtual ICollection<RoommateProfile> RoommateProfiles { get; set; } = new List<RoommateProfile>();

    public virtual ICollection<Tenancy> Tenancies { get; set; } = new List<Tenancy>();
}
