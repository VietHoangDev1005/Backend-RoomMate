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
}
