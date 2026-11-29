namespace RoomMate.Application.ServiceInterfaces;

/// <summary>Người dùng Google/Facebook sau khi kiểm tra token. Email null khi tài khoản Facebook không chia sẻ email.</summary>
public record ExternalIdentity(string Provider, string ProviderUserId, string? Email, bool EmailVerified, string FullName, string? AvatarUrl);

/// <summary>
/// Kiểm tra token do SDK Google/Facebook cấp cho app (FR-AUTH-10). Token sai, hết hạn hoặc cấp cho app khác: 401 INVALID_EXTERNAL_TOKEN;
/// chưa cấu hình: 503 EXTERNAL_LOGIN_NOT_CONFIGURED; Google/Facebook không trả lời: 503 EXTERNAL_PROVIDER_UNAVAILABLE.
/// </summary>
public interface IExternalLoginVerifier
{
    Task<ExternalIdentity> VerifyGoogleAsync(string idToken, CancellationToken ct);

    Task<ExternalIdentity> VerifyFacebookAsync(string accessToken, CancellationToken ct);
}

public static class ExternalLoginProvider
{
    public const string Google = nameof(Google);
    public const string Facebook = nameof(Facebook);
}
