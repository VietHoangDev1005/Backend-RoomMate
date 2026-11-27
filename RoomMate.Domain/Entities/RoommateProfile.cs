using System;
using System.Collections.Generic;

namespace RoomMate.Domain.Entities;

/// <summary>
/// Hồ sơ tìm bạn ở ghép, mỗi người một hồ sơ - BR-40 đến BR-43.
/// </summary>
public partial class RoommateProfile
{
    public Guid UserId { get; set; }

    /// <summary>
    /// Công tắc người dùng tự bật tắt (FR-RM-02); tự tắt khi 60 ngày không cập nhật (BR-41).
    /// </summary>
    public bool IsActive { get; set; }

    /// <summary>
    /// Tạm ẩn do 5 người báo cáo (BR-36), chỉ Admin gỡ. Gợi ý chỉ lấy hồ sơ is_active AND suspended_at IS NULL.
    /// </summary>
    public DateTime? SuspendedAt { get; set; }

    public Guid? CampusId { get; set; }

    /// <summary>
    /// Mã tỉnh (wards.province_code), dùng cho lọc cứng (c) của BR-42.
    /// </summary>
    public string ProvinceCode { get; set; } = null!;

    /// <summary>
    /// Id xã/phường mong muốn, tối đa 5.
    /// </summary>
    public List<int> PreferredWardIds { get; set; } = null!;

    public long BudgetMin { get; set; }

    public long BudgetMax { get; set; }

    public DateOnly MoveInDate { get; set; }

    public string PreferredGender { get; set; } = null!;

    public string SleepSchedule { get; set; } = null!;

    public short Cleanliness { get; set; }

    public short NoiseTolerance { get; set; }

    public bool Smokes { get; set; }

    public bool HasPet { get; set; }

    public bool AcceptsPet { get; set; }

    public string GuestFrequency { get; set; } = null!;

    public string? Bio { get; set; }

    public bool HasRoom { get; set; }

    public Guid? RoomId { get; set; }

    public Guid? TenancyId { get; set; }

    public DateTime? DeactivatedAt { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public virtual Campus? Campus { get; set; }

    public virtual Room? Room { get; set; }

    public virtual Tenancy? Tenancy { get; set; }

    public virtual User User { get; set; } = null!;
}
