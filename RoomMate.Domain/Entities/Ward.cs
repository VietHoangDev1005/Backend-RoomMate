using System;
using System.Collections.Generic;

namespace RoomMate.Domain.Entities;

/// <summary>
/// Xã/phường/đặc khu, kèm tỉnh/thành (địa giới 2 cấp từ 01/07/2025), đồng bộ từ provinces.open-api.vn theo mã của Quyết định 19/2025/QĐ-TTg.
/// </summary>
public partial class Ward
{
    public int Id { get; set; }

    /// <summary>
    /// Mã đơn vị hành chính cấp xã do Nhà nước ban hành; khóa để đồng bộ.
    /// </summary>
    public string Code { get; set; } = null!;

    public string Name { get; set; } = null!;

    public string Kind { get; set; } = null!;

    public string ProvinceCode { get; set; } = null!;

    public string ProvinceName { get; set; } = null!;

    public string ProvinceKind { get; set; } = null!;

    /// <summary>
    /// Thời điểm xã/phường không còn trong danh mục (bị sáp nhập hoặc giải thể); null = đang dùng.
    /// </summary>
    public DateTime? RetiredAt { get; set; }

    /// <summary>
    /// Xã/phường mới tiếp nhận xã/phường đã ngừng; null nếu chưa xác định được (Admin xem log đồng bộ).
    /// </summary>
    public int? ReplacedById { get; set; }

    public virtual ICollection<Campus> Campuses { get; set; } = new List<Campus>();

    public virtual ICollection<Ward> InverseReplacedBy { get; set; } = new List<Ward>();

    public virtual ICollection<Property> Properties { get; set; } = new List<Property>();

    public virtual Ward? ReplacedBy { get; set; }
}
