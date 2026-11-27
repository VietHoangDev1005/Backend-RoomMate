using System;
using System.Collections.Generic;

namespace RoomMate.Domain.Entities;

/// <summary>
/// Tin nhắn; khóa bigint tự tăng để phân trang theo thứ tự - BR-31. sender_id null = tin nhắn hệ thống.
/// </summary>
public partial class Message
{
    public long Id { get; set; }

    public Guid ConversationId { get; set; }

    public Guid? SenderId { get; set; }

    public string Type { get; set; } = null!;

    public string? Content { get; set; }

    public List<string> ImageUrls { get; set; } = null!;

    public DateTime CreatedAt { get; set; }

    public DateTime? DeletedAt { get; set; }

    public virtual Conversation Conversation { get; set; } = null!;

    public virtual User? Sender { get; set; }
}
