using System;
using System.Collections.Generic;

namespace RoomMate.Domain.Entities;

/// <summary>
/// Xã/phường/đặc khu, kèm tỉnh/thành (địa giới 2 cấp từ 01/07/2025), import từ CSV - FR-ADM-07.
/// </summary>
public partial class Ward
{
    public int Id { get; set; }

    public string Code { get; set; } = null!;

    public string Name { get; set; } = null!;

    public string Kind { get; set; } = null!;

    public string ProvinceCode { get; set; } = null!;

    public string ProvinceName { get; set; } = null!;

    public string ProvinceKind { get; set; } = null!;

    public virtual ICollection<Campus> Campuses { get; set; } = new List<Campus>();

    public virtual ICollection<Property> Properties { get; set; } = new List<Property>();
}
