namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class MessageType
{
    public const string Text = nameof(Text);
    public const string Image = nameof(Image);
    public const string System = nameof(System);
    public const string RoomCard = nameof(RoomCard);
}
