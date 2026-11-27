namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class WaterBillingType
{
    public const string PerCubicMeter = nameof(PerCubicMeter);
    public const string PerPerson = nameof(PerPerson);
    public const string FixedPerRoom = nameof(FixedPerRoom);
}
