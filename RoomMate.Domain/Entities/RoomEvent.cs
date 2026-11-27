using System;
using System.Collections.Generic;

namespace RoomMate.Domain.Entities;

/// <summary>
/// Lượt xem và lượt bấm Hiện số (BR-25, BR-26, FR-LIST-08, FR-SRCH-10). Job xóa dòng quá 30 ngày.
/// </summary>
public partial class RoomEvent
{
    public long Id { get; set; }

    public Guid RoomId { get; set; }

    /// <summary>
    /// &quot;u:{userId}&quot; hoặc &quot;d:{deviceId}&quot; với Khách. Chỉ thêm View khi người này chưa có View cho phòng trong 24 giờ qua; chủ trọ xem tin của mình không thêm.
    /// </summary>
    public string ViewerKey { get; set; } = null!;

    public string EventType { get; set; } = null!;

    public DateTime CreatedAt { get; set; }

    public virtual Room Room { get; set; } = null!;
}
