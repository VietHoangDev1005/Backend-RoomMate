using System;
using System.Collections.Generic;
using NetTopologySuite.Geometries;

namespace RoomMate.Domain.Entities;

/// <summary>
/// Cơ sở trường, kèm thông tin trường. Danh mục đang được dùng thì chỉ ẩn, không xóa - BR-83.
/// </summary>
public partial class Campus
{
    public Guid Id { get; set; }

    public string SchoolName { get; set; } = null!;

    public string? SchoolShortName { get; set; }

    public string? SchoolNameEn { get; set; }

    public string? SchoolLogoUrl { get; set; }

    public string Name { get; set; } = null!;

    public string Address { get; set; } = null!;

    public int WardId { get; set; }

    /// <summary>
    /// NetTopologySuite: X = kinh độ, Y = vĩ độ.
    /// </summary>
    public Point Location { get; set; } = null!;

    public bool IsHidden { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public virtual ICollection<PropertyCampusTravel> PropertyCampusTravels { get; set; } = new List<PropertyCampusTravel>();

    public virtual ICollection<RoommateProfile> RoommateProfiles { get; set; } = new List<RoommateProfile>();

    public virtual ICollection<User> Users { get; set; } = new List<User>();

    public virtual Ward Ward { get; set; } = null!;
}
