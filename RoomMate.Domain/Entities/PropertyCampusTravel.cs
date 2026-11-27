using System;
using System.Collections.Generic;

namespace RoomMate.Domain.Entities;

/// <summary>
/// Thời gian đi từ dãy trọ đến các cơ sở trường trong 10 km, tính sẵn bằng OpenRouteService - BR-22.
/// </summary>
public partial class PropertyCampusTravel
{
    public Guid PropertyId { get; set; }

    public Guid CampusId { get; set; }

    public int StraightLineMeters { get; set; }

    public int? RoadDistanceMeters { get; set; }

    public int? WalkSeconds { get; set; }

    public int? BikeSeconds { get; set; }

    /// <summary>
    /// Lấy từ profile ô tô của OpenRouteService làm giá trị gần đúng.
    /// </summary>
    public int? MotorbikeSeconds { get; set; }

    public DateTime? ComputedAt { get; set; }

    public virtual Campus Campus { get; set; } = null!;

    public virtual Property Property { get; set; } = null!;
}
