using System;
using System.Collections.Generic;

namespace RoomMate.Domain.Entities;

/// <summary>
/// Danh mục tiện ích, tên hai ngôn ngữ (NFR-16). Chỉ ẩn, không xóa (BR-83) vì rooms.amenity_ids trỏ tới.
/// </summary>
public partial class Amenity
{
    public int Id { get; set; }

    public string Code { get; set; } = null!;

    public string NameVi { get; set; } = null!;

    public string NameEn { get; set; } = null!;

    public string? Icon { get; set; }

    public short SortOrder { get; set; }

    public bool IsHidden { get; set; }
}
