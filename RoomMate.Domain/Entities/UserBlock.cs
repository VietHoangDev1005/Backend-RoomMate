using System;
using System.Collections.Generic;

namespace RoomMate.Domain.Entities;

/// <summary>
/// Block: chặn người dùng (BR-31, BR-42). HideRoommate: chỉ ẩn hồ sơ ở ghép khỏi gợi ý (FR-RM-07).
/// </summary>
public partial class UserBlock
{
    public Guid BlockerId { get; set; }

    public Guid BlockedId { get; set; }

    public string Kind { get; set; } = null!;

    public DateTime CreatedAt { get; set; }

    public virtual User Blocked { get; set; } = null!;

    public virtual User Blocker { get; set; } = null!;
}
