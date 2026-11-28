namespace RoomMate.Domain.Settings;

/// <summary>BR-05: đăng nhập sai liên tiếp 5 lần thì khóa đăng nhập 15 phút. Mục "Login" trong appsettings.</summary>
public class LoginSettings
{
    public int MaxFailedAttempts { get; set; } = 5;

    public int LockMinutes { get; set; } = 15;
}
