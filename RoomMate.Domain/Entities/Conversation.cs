using System;
using System.Collections.Generic;

namespace RoomMate.Domain.Entities;

/// <summary>
/// Hội thoại. RoomInquiry: a = người thuê, b = chủ trọ (BR-30). Roommate: cũng là lời mời ở ghép, a = người mời, b = người nhận; chỉ chat được khi request_status = Accepted (BR-44). Household: chat nhóm của lượt thuê, thành viên lấy từ tenancy_members.
/// </summary>
public partial class Conversation
{
    public Guid Id { get; set; }

    public string Type { get; set; } = null!;

    public Guid? RoomId { get; set; }

    public Guid? TenancyId { get; set; }

    public Guid? UserAId { get; set; }

    public Guid? UserBId { get; set; }

    /// <summary>
    /// Id tin nhắn cuối người a đã đọc (không có khóa ngoại để tránh vòng tham chiếu với messages). Household lưu ở tenancy_members.last_read_message_id.
    /// </summary>
    public long? UserALastReadId { get; set; }

    public long? UserBLastReadId { get; set; }

    public string? RequestStatus { get; set; }

    public string? RequestMessage { get; set; }

    /// <summary>
    /// Lời mời ở ghép hết hạn sau 7 ngày; bị từ chối thì 30 ngày sau mới mời lại được (kiểm tra ở service).
    /// </summary>
    public DateTime? RequestExpiresAt { get; set; }

    public DateTime? RespondedAt { get; set; }

    public DateTime? LastMessageAt { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public virtual ICollection<Message> Messages { get; set; } = new List<Message>();

    public virtual Room? Room { get; set; }

    public virtual Tenancy? Tenancy { get; set; }

    public virtual User? UserA { get; set; }

    public virtual User? UserB { get; set; }
}
