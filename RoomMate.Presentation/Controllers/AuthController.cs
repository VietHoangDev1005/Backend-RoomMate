using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;

namespace RoomMate.Presentation.Controllers;

/// <summary>Tài khoản và xác thực (FR-AUTH-01 đến FR-AUTH-05).</summary>
[ApiController]
[Route("api/auth")]
public sealed class AuthController(IAuthService authService) : ControllerBase
{
    /// <summary>Đăng ký: lưu tài khoản chưa xác minh và gửi mã OTP 6 số về email.</summary>
    [HttpPost("register")]
    [ProducesResponseType<OtpSentResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Register(RegisterRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await authService.RegisterAsync(request, Client(), ct));

    /// <summary>Gửi lại mã OTP đăng ký (cách lần trước tối thiểu 60 giây).</summary>
    [HttpPost("register/resend-otp")]
    [ProducesResponseType<OtpSentResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ResendOtp(ResendOtpRequest request, CancellationToken ct) =>
        Ok(await authService.ResendRegisterOtpAsync(request, Client(), ct));

    /// <summary>Xác minh mã OTP: kích hoạt tài khoản và trả về token đăng nhập.</summary>
    [HttpPost("register/verify-otp")]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> VerifyOtp(VerifyOtpRequest request, CancellationToken ct) =>
        Ok(await authService.VerifyRegisterOtpAsync(request, Client(), ct));

    /// <summary>Đăng nhập bằng email hoặc số điện thoại và mật khẩu.</summary>
    [HttpPost("login")]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken ct) =>
        Ok(await authService.LoginAsync(request, Client(), ct));

    /// <summary>
    /// FR-AUTH-10: { token = ID token của Google Sign-In, role?, phone?, language?, acceptTerms }. Lần đầu chưa có tài khoản trả 400
    /// REGISTRATION_REQUIRED: app hỏi vai trò (và số điện thoại nếu là chủ trọ), đồng ý điều khoản rồi gửi lại cùng token.
    /// </summary>
    [HttpPost("google")]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Google(ExternalLoginRequest request, CancellationToken ct) =>
        Ok(await authService.ExternalLoginAsync(ExternalLoginProvider.Google, request, Client(), ct));

    /// <summary>FR-AUTH-10: { token = access token của Facebook Login, ... } như /google; cần quyền email.</summary>
    [HttpPost("facebook")]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Facebook(ExternalLoginRequest request, CancellationToken ct) =>
        Ok(await authService.ExternalLoginAsync(ExternalLoginProvider.Facebook, request, Client(), ct));

    /// <summary>Đổi refresh token lấy cặp token mới.</summary>
    [HttpPost("refresh")]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Refresh(RefreshTokenRequest request, CancellationToken ct) =>
        Ok(await authService.RefreshAsync(request, Client(), ct));

    /// <summary>Đăng xuất thiết bị hiện tại (thu hồi refresh token gửi lên).</summary>
    [HttpPost("logout")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> Logout(RefreshTokenRequest request, CancellationToken ct)
    {
        await authService.LogoutAsync(request, ct);
        return NoContent();
    }

    /// <summary>Đăng xuất tất cả thiết bị (cần access token).</summary>
    [Authorize]
    [HttpPost("logout-all")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> LogoutAll(CancellationToken ct)
    {
        await authService.LogoutAllAsync(CurrentUserId(), ct);
        return NoContent();
    }

    /// <summary>Quên mật khẩu: gửi mã OTP về email của tài khoản (nhập email hoặc số điện thoại).</summary>
    [HttpPost("password/forgot")]
    [ProducesResponseType<OtpSentResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordRequest request, CancellationToken ct) =>
        Ok(await authService.ForgotPasswordAsync(request, Client(), ct));

    /// <summary>Đặt mật khẩu mới bằng mã OTP.</summary>
    [HttpPost("password/reset")]
    [ProducesResponseType<MessageResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest request, CancellationToken ct) =>
        Ok(await authService.ResetPasswordAsync(request, Client(), ct));

    /// <summary>Đổi mật khẩu (cần access token); trả về token mới, các thiết bị khác bị đăng xuất.</summary>
    [Authorize]
    [HttpPost("password/change")]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request, CancellationToken ct) =>
        Ok(await authService.ChangePasswordAsync(CurrentUserId(), request, Client(), ct));

    private Guid CurrentUserId() => Guid.Parse(User.FindFirst("sub")!.Value);

    private ClientInfo Client() =>
        new(HttpContext.Connection.RemoteIpAddress?.ToString(), Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua : null);
}
