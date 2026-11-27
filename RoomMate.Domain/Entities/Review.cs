using System;
using System.Collections.Generic;

namespace RoomMate.Domain.Entities;

/// <summary>
/// Đánh giá phòng - BR-34, BR-35. Sửa được trong 7 ngày kể từ created_at; chủ trọ trả lời một lần; chỉ Admin ẩn.
/// </summary>
public partial class Review
{
    public Guid Id { get; set; }

    public Guid RoomId { get; set; }

    public Guid ReviewerId { get; set; }

    public short Rating { get; set; }

    public string Comment { get; set; } = null!;

    public string? LandlordReply { get; set; }

    public DateTime? LandlordRepliedAt { get; set; }

    public bool IsHidden { get; set; }

    public string? HiddenReason { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public virtual User Reviewer { get; set; } = null!;

    public virtual Room Room { get; set; } = null!;
}
