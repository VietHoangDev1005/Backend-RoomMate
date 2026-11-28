using Microsoft.AspNetCore.Mvc;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;

namespace RoomMate.Presentation.Controllers;

/// <summary>Đăng ký tài khoản và xác minh email bằng OTP (FR-AUTH-01).</summary>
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

    private ClientInfo Client() =>
        new(HttpContext.Connection.RemoteIpAddress?.ToString(), Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua : null);
}
