namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class RoomType
{
    public const string BoardingRoom = nameof(BoardingRoom);
    public const string MiniApartment = nameof(MiniApartment);
    public const string Dormitory = nameof(Dormitory);
    public const string WholeHouse = nameof(WholeHouse);
}
