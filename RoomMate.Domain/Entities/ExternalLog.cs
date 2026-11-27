using System;
using System.Collections.Generic;

namespace RoomMate.Domain.Entities;

/// <summary>
/// Mỗi lần gọi dịch vụ ngoài (Gemini, OpenRouteService, gửi email SMTP): đếm hạn mức ngày (NFR-12), log AI (FR-AI-04), lượt AI theo người/thiết bị/IP (BR-70). Giữ 180 ngày (NFR-14).
/// </summary>
public partial class ExternalLog
{
    public long Id { get; set; }

    public string Provider { get; set; } = null!;

    public string? Feature { get; set; }

    public Guid? UserId { get; set; }

    public string? DeviceId { get; set; }

    public string? IpAddress { get; set; }

    public string? Model { get; set; }

    public int? InputTokens { get; set; }

    public int? OutputTokens { get; set; }

    public int? LatencyMs { get; set; }

    public bool Success { get; set; }

    public string? ErrorCode { get; set; }

    /// <summary>
    /// false khi lỗi hoặc dùng lại kết quả cache (không trừ lượt - BR-73, BR-74).
    /// </summary>
    public bool CountedTowardQuota { get; set; }

    /// <summary>
    /// NlSearch: SHA-256 của câu đã chuẩn hóa. Cache BR-74 = dòng thành công mới nhất cùng query_hash trong 30 ngày; result là bộ lọc JSON.
    /// </summary>
    public string? QueryHash { get; set; }

    public string? Result { get; set; }

    public DateTime CreatedAt { get; set; }

    public virtual User? User { get; set; }
}
