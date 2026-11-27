using System;
using System.Collections.Generic;

namespace RoomMate.Domain.Entities;

/// <summary>
/// Nhật ký chỉ thêm, không sửa, không xóa (trigger chặn): thao tác Admin (BR-81) và lịch sử sửa/xóa chi tiêu (BR-66, target_type = SharedExpense).
/// </summary>
public partial class AuditLog
{
    public Guid Id { get; set; }

    public Guid ActorId { get; set; }

    public string Action { get; set; } = null!;

    public string TargetType { get; set; } = null!;

    public string TargetId { get; set; } = null!;

    public string? Reason { get; set; }

    public string? OldData { get; set; }

    public string? NewData { get; set; }

    public DateTime CreatedAt { get; set; }

    public virtual User Actor { get; set; } = null!;
}
