namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class InvoiceItemType
{
    public const string Rent = nameof(Rent);
    public const string Electricity = nameof(Electricity);
    public const string Water = nameof(Water);
    public const string Internet = nameof(Internet);
    public const string Trash = nameof(Trash);
    public const string Parking = nameof(Parking);
    public const string Other = nameof(Other);
    public const string Discount = nameof(Discount);
}
