namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class ExternalProvider
{
    public const string Gemini = nameof(Gemini);
    public const string OpenRouteService = nameof(OpenRouteService);
    public const string Smtp = nameof(Smtp);
}
