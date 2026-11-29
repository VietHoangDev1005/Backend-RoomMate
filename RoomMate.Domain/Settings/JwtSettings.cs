namespace RoomMate.Domain.Settings;

/// <summary>Mục "Jwt" trong appsettings. BR-06: access token 15 phút, refresh token 30 ngày.</summary>
public class JwtSettings
{
    /// <summary>Khóa ký HMAC-SHA256, tối thiểu 32 ký tự. Bắt buộc, không commit lên Git.</summary>
    public string Key { get; set; } = "";

    public string Issuer { get; set; } = "RoomMate";

    public string Audience { get; set; } = "RoomMate";

    public int AccessTokenExpiryMinutes { get; set; } = 15;

    public int RefreshTokenExpiryDays { get; set; } = 30;
}
