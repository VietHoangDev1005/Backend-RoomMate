using System;
using System.Collections.Generic;

namespace RoomMate.Domain.Entities;

/// <summary>
/// Báo cáo vi phạm - BR-36. target_id là uuid, hoặc số với tin nhắn.
/// </summary>
public partial class Report
{
    public Guid Id { get; set; }

    public Guid ReporterId { get; set; }

    public string TargetType { get; set; } = null!;

    public string TargetId { get; set; } = null!;

    public string Reason { get; set; } = null!;

    public string? Description { get; set; }

    public string Status { get; set; } = null!;

    public string? Action { get; set; }

    public Guid? HandledById { get; set; }

    public DateTime? HandledAt { get; set; }

    public string? HandlerNote { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public virtual User? HandledBy { get; set; }

    public virtual User Reporter { get; set; } = null!;
}
