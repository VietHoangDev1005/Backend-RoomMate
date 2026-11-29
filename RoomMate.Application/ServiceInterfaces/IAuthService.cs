using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;
using RoomMate.Domain.Entities;

namespace RoomMate.Application.ServiceInterfaces;

public interface IAuthService
{
    /// <summary>FR-AUTH-01: lưu tài khoản chưa xác minh và gửi OTP về email.</summary>
    Task<OtpSentResponse> RegisterAsync(RegisterRequest request, ClientInfo client, CancellationToken ct);

    /// <summary>Gửi lại OTP đăng ký (BR-03, BR-04).</summary>
    Task<OtpSentResponse> ResendRegisterOtpAsync(ResendOtpRequest request, ClientInfo client, CancellationToken ct);

    /// <summary>Nhập đúng OTP thì kích hoạt tài khoản và đăng nhập luôn.</summary>
    Task<AuthResponse> VerifyRegisterOtpAsync(VerifyOtpRequest request, ClientInfo client, CancellationToken ct);

    /// <summary>FR-AUTH-02: đăng nhập bằng email hoặc số điện thoại; sai 5 lần liên tiếp thì khóa 15 phút (BR-05).</summary>
    Task<AuthResponse> LoginAsync(LoginRequest request, ClientInfo client, CancellationToken ct);

    /// <summary>
    /// FR-AUTH-10: đăng nhập bằng Google hoặc Facebook (provider = ExternalLoginProvider). Đã gắn tài khoản thì đăng nhập; email đã
    /// có tài khoản thì gắn vào tài khoản đó; chưa có thì tạo tài khoản mới (cần vai trò, đồng ý điều khoản).
    /// </summary>
    Task<AuthResponse> ExternalLoginAsync(string provider, ExternalLoginRequest request, ClientInfo client, CancellationToken ct);

    /// <summary>BR-06: đổi refresh token lấy cặp token mới; token cũ bị thu hồi.</summary>
    Task<AuthResponse> RefreshAsync(RefreshTokenRequest request, ClientInfo client, CancellationToken ct);

    /// <summary>FR-AUTH-05: đăng xuất thiết bị hiện tại.</summary>
    Task LogoutAsync(RefreshTokenRequest request, CancellationToken ct);

    /// <summary>FR-AUTH-05: đăng xuất tất cả thiết bị.</summary>
    Task LogoutAllAsync(Guid userId, CancellationToken ct);

    /// <summary>FR-AUTH-03: gửi OTP đặt lại mật khẩu về email của tài khoản.</summary>
    Task<OtpSentResponse> ForgotPasswordAsync(ForgotPasswordRequest request, ClientInfo client, CancellationToken ct);

    /// <summary>FR-AUTH-03: đặt mật khẩu mới bằng OTP; thu hồi mọi phiên (BR-06).</summary>
    Task<MessageResponse> ResetPasswordAsync(ResetPasswordRequest request, ClientInfo client, CancellationToken ct);

    /// <summary>FR-AUTH-04: đổi mật khẩu khi đã đăng nhập; thu hồi phiên cũ, cấp phiên mới cho thiết bị này.</summary>
    Task<AuthResponse> ChangePasswordAsync(Guid userId, ChangePasswordRequest request, ClientInfo client, CancellationToken ct);

    /// <summary>FR-AUTH-08: gửi OTP về email mới (cần nhập lại mật khẩu).</summary>
    Task<OtpSentResponse> RequestEmailChangeAsync(Guid userId, ChangeEmailRequest request, ClientInfo client, CancellationToken ct);

    /// <summary>FR-AUTH-08: nhập đúng OTP thì đổi email.</summary>
    Task<UserResponse> VerifyEmailChangeAsync(Guid userId, VerifyChangeEmailRequest request, CancellationToken ct);
}

public record EmailMessage(string ToEmail, string ToName, string Subject, string HtmlBody, string TextBody);

/// <summary>Gửi email. Bản cài đặt: SMTP (MailKit) hoặc ghi log khi chưa cấu hình SMTP.</summary>
public interface IEmailSender
{
    /// <summary>Ném lỗi nếu không gửi được.</summary>
    Task SendAsync(EmailMessage message, CancellationToken ct);
}

public interface IPasswordHashService
{
    string Hash(string password);

    bool Verify(string hash, string password);
}

public record IssuedTokens(
    string AccessToken,
    DateTime AccessTokenExpiresAt,
    string RefreshToken,
    string RefreshTokenHash,
    DateTime RefreshTokenExpiresAt);

public interface ITokenService
{
    IssuedTokens Issue(User user, DateTime now);

    /// <summary>Băm refresh token (SHA-256) để tra trong database; database chỉ lưu bản băm.</summary>
    string HashRefreshToken(string refreshToken);
}
