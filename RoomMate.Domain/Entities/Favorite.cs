using System;
using System.Collections.Generic;

namespace RoomMate.Domain.Entities;

/// <summary>
/// Tin đã lưu, tối đa 200 (BR-37). Phòng đã xóa mềm hoặc ngừng hiển thị vẫn nằm trong danh sách với nhãn &quot;Không còn hiển thị&quot;: khi đọc phải dùng IgnoreQueryFilters().
/// </summary>
public partial class Favorite
{
    public Guid UserId { get; set; }

    public Guid RoomId { get; set; }

    public DateTime CreatedAt { get; set; }

    public virtual Room Room { get; set; } = null!;

    public virtual User User { get; set; } = null!;
}
