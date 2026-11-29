using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Google.Apis.Auth;
using Microsoft.Extensions.Options;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.Exceptions;
using RoomMate.Domain.Settings;

namespace RoomMate.Infrastructure.ExternalServices;

/// <summary>
/// FR-AUTH-10. Google: kiểm tra chữ ký, hạn, issuer và audience của ID token bằng thư viện Google.Apis.Auth (có sẵn qua FirebaseAdmin),
/// audience phải là một trong các Client ID của RoomMate. Facebook: hỏi Graph API debug_token bằng app access token để chắc token
/// cấp cho đúng app RoomMate rồi mới đọc hồ sơ; Facebook chỉ trả email đã xác nhận.
/// </summary>
public sealed class ExternalLoginVerifier : IExternalLoginVerifier
{
    private readonly ExternalAuthSettings settings;
    private readonly HttpClient http;

    public ExternalLoginVerifier(IOptions<ExternalAuthSettings> options)
    {
        settings = options.Value;
        http = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(15) })
        {
            BaseAddress = new Uri("https://graph.facebook.com/"),
            Timeout = TimeSpan.FromSeconds(10),
        };
    }

    public async Task<ExternalIdentity> VerifyGoogleAsync(string idToken, CancellationToken ct)
    {
        var clientIds = settings.Google.ClientIds.Where(id => !string.IsNullOrWhiteSpace(id)).ToList();
        if (clientIds.Count == 0) throw NotConfigured(ExternalLoginProvider.Google);
        GoogleJsonWebSignature.Payload payload;
        try
        {
            payload = await GoogleJsonWebSignature.ValidateAsync(idToken, new GoogleJsonWebSignature.ValidationSettings { Audience = clientIds });
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // Không tải được khóa công khai của Google.
            throw Unavailable(ExternalLoginProvider.Google);
        }
        catch (Exception)
        {
            // InvalidJwtException, hoặc lỗi đọc JSON/base64 khi token sai định dạng: đều là token không hợp lệ.
            throw InvalidToken(ExternalLoginProvider.Google);
        }

        return new ExternalIdentity(ExternalLoginProvider.Google, payload.Subject, payload.Email?.Trim().ToLowerInvariant(),
            payload.EmailVerified, payload.Name ?? "", payload.Picture);
    }

    public async Task<ExternalIdentity> VerifyFacebookAsync(string accessToken, CancellationToken ct)
    {
        var fb = settings.Facebook;
        if (string.IsNullOrWhiteSpace(fb.AppId) || string.IsNullOrWhiteSpace(fb.AppSecret)) throw NotConfigured(ExternalLoginProvider.Facebook);
        try
        {
            // 1. Token có hợp lệ và cấp cho đúng app RoomMate không (chặn token của app khác đem sang dùng).
            var debug = await http.GetFromJsonAsync<JsonElement>(
                $"{fb.GraphVersion}/debug_token?input_token={Uri.EscapeDataString(accessToken)}&access_token={Uri.EscapeDataString($"{fb.AppId}|{fb.AppSecret}")}", ct);
            var data = debug.GetProperty("data");
            if (!data.TryGetProperty("is_valid", out var valid) || !valid.GetBoolean()
                || data.GetProperty("app_id").GetString() != fb.AppId || !data.TryGetProperty("user_id", out var userId))
                throw InvalidToken(ExternalLoginProvider.Facebook);

            // 2. Hồ sơ; appsecret_proof chứng minh request đến từ server có App Secret.
            var proof = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(fb.AppSecret), Encoding.UTF8.GetBytes(accessToken)));
            var me = await http.GetFromJsonAsync<JsonElement>(
                $"{fb.GraphVersion}/me?fields=id,name,email,picture.width(400).height(400)&access_token={Uri.EscapeDataString(accessToken)}&appsecret_proof={proof}", ct);
            var id = me.GetProperty("id").GetString();
            if (id != userId.GetString()) throw InvalidToken(ExternalLoginProvider.Facebook);
            var email = me.TryGetProperty("email", out var e) ? e.GetString()?.Trim().ToLowerInvariant() : null;
            var picture = me.TryGetProperty("picture", out var p) && p.TryGetProperty("data", out var pd) && pd.TryGetProperty("url", out var url) ? url.GetString() : null;
            return new ExternalIdentity(ExternalLoginProvider.Facebook, id!, email, email is not null,
                me.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "", picture);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is { } status && (int)status is >= 400 and < 500)
        {
            // Graph API trả 400/401 khi token sai hoặc hết hạn.
            throw InvalidToken(ExternalLoginProvider.Facebook);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw Unavailable(ExternalLoginProvider.Facebook);
        }
    }

    private static AppException InvalidToken(string provider) =>
        new(401, "INVALID_EXTERNAL_TOKEN", $"The {provider} sign-in is invalid or has expired. Please try again.");

    private static AppException NotConfigured(string provider) =>
        new(503, "EXTERNAL_LOGIN_NOT_CONFIGURED", $"Sign in with {provider} is not available right now.");

    private static AppException Unavailable(string provider) =>
        new(503, "EXTERNAL_PROVIDER_UNAVAILABLE", $"{provider} is not responding. Please try again later.");
}
