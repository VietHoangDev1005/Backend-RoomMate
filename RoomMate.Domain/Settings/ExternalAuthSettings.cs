namespace RoomMate.Domain.Settings;

/// <summary>
/// FR-AUTH-10: mục "ExternalAuth" trong appsettings. Google: các OAuth Client ID (Web, Android, iOS) được chấp nhận làm audience
/// của ID token. Facebook: App ID và App Secret để kiểm tra access token. Để trống thì nút đăng nhập tương ứng trả 503.
/// </summary>
public class ExternalAuthSettings
{
    public GoogleAuthSettings Google { get; set; } = new();

    public FacebookAuthSettings Facebook { get; set; } = new();
}

public class GoogleAuthSettings
{
    public List<string> ClientIds { get; set; } = [];
}

public class FacebookAuthSettings
{
    public string AppId { get; set; } = "";

    /// <summary>Bí mật: đặt trong appsettings.Development.json hoặc biến môi trường ExternalAuth__Facebook__AppSecret.</summary>
    public string AppSecret { get; set; } = "";

    public string GraphVersion { get; set; } = "v21.0";
}
