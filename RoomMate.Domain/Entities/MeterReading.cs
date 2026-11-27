using System;
using System.Collections.Generic;

namespace RoomMate.Domain.Entities;

/// <summary>
/// Chỉ số đồng hồ theo kỳ - BR-54. Chỉ số người thuê gửi (PendingConfirmation) chỉ dùng sau khi chủ trọ xác nhận.
/// </summary>
public partial class MeterReading
{
    public Guid Id { get; set; }

    public Guid TenancyId { get; set; }

    /// <summary>
    /// Ngày đầu tháng của kỳ (YYYY-MM-01). Với chỉ số đầu (is_initial) là tháng bắt đầu thuê.
    /// </summary>
    public DateOnly Period { get; set; }

    public bool IsInitial { get; set; }

    public int ElectricityReading { get; set; }

    public int? WaterReading { get; set; }

    /// <summary>
    /// Có giá trị khi thay đồng hồ điện trong kỳ. Tiêu thụ = (electricity_old_final - chỉ số kỳ trước) + (electricity_reading - electricity_new_start). Không thay thì = electricity_reading - chỉ số kỳ trước. Nước tính tương tự.
    /// </summary>
    public int? ElectricityOldFinal { get; set; }

    public int? ElectricityNewStart { get; set; }

    public int? WaterOldFinal { get; set; }

    public int? WaterNewStart { get; set; }

    public string? PhotoUrl { get; set; }

    public bool AiExtracted { get; set; }

    public Guid SubmittedById { get; set; }

    public string Status { get; set; } = null!;

    public Guid? ConfirmedById { get; set; }

    public DateTime? ConfirmedAt { get; set; }

    public DateTime CreatedAt { get; set; }

    public virtual User? ConfirmedBy { get; set; }

    public virtual User SubmittedBy { get; set; } = null!;

    public virtual Tenancy Tenancy { get; set; } = null!;
}
