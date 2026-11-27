namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class BlockKind
{
    public const string Block = nameof(Block);
    public const string HideRoommate = nameof(HideRoommate);
}
