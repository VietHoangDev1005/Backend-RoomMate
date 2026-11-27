namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class FeeBillingType
{
    public const string PerRoom = nameof(PerRoom);
    public const string PerPerson = nameof(PerPerson);
}
