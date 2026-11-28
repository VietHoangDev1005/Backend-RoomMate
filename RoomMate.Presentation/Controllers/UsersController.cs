using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;

namespace RoomMate.Presentation.Controllers;

/// <summary>Tài khoản của người đang đăng nhập (FR-AUTH-06 đến FR-AUTH-09).</summary>
[ApiController]
[Authorize]
[Route("api/users/me")]
public sealed class UsersController(IUserService userService, IAuthService authService) : ControllerBase
{
    /// <summary>Xem hồ sơ.</summary>
    [HttpGet]
    [ProducesResponseType<ProfileResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetProfile(CancellationToken ct) => Ok(await userService.GetProfileAsync(UserId(), ct));

    /// <summary>Sửa hồ sơ (gửi đủ các trường; trường để trống là xóa giá trị).</summary>
    [HttpPut]
    [ProducesResponseType<ProfileResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateProfile(UpdateProfileRequest request, CancellationToken ct) =>
        Ok(await userService.UpdateProfileAsync(UserId(), request, ct));

    /// <summary>Xóa tài khoản (nhập lại mật khẩu).</summary>
    [HttpDelete]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> DeleteAccount(DeleteAccountRequest request, CancellationToken ct)
    {
        await userService.DeleteAccountAsync(UserId(), request, ct);
        return NoContent();
    }

    /// <summary>Xem tài khoản nhận tiền; 404 nếu chưa khai báo.</summary>
    [HttpGet("payout-account")]
    [ProducesResponseType<PayoutAccountResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPayoutAccount(CancellationToken ct) =>
        await userService.GetPayoutAccountAsync(UserId(), ct) is { } account
            ? Ok(account)
            : NotFound(new { code = "PAYOUT_ACCOUNT_NOT_FOUND", message = "You haven't added a payout account yet." });

    /// <summary>Khai báo hoặc sửa tài khoản nhận tiền.</summary>
    [HttpPut("payout-account")]
    [ProducesResponseType<PayoutAccountResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> SavePayoutAccount(PayoutAccountRequest request, CancellationToken ct) =>
        Ok(await userService.SavePayoutAccountAsync(UserId(), request, ct));

    [HttpDelete("payout-account")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> DeletePayoutAccount(CancellationToken ct)
    {
        await userService.DeletePayoutAccountAsync(UserId(), ct);
        return NoContent();
    }

    /// <summary>Đổi email: gửi mã xác nhận về email mới (nhập lại mật khẩu).</summary>
    [HttpPost("email/change")]
    [ProducesResponseType<OtpSentResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> RequestEmailChange(ChangeEmailRequest request, CancellationToken ct) =>
        Ok(await authService.RequestEmailChangeAsync(UserId(), request, Client(), ct));

    /// <summary>Đổi email: nhập mã xác nhận.</summary>
    [HttpPost("email/verify")]
    [ProducesResponseType<UserResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> VerifyEmailChange(VerifyChangeEmailRequest request, CancellationToken ct) =>
        Ok(await authService.VerifyEmailChangeAsync(UserId(), request, ct));

    private Guid UserId() => Guid.Parse(User.FindFirst("sub")!.Value);

    private ClientInfo Client() =>
        new(HttpContext.Connection.RemoteIpAddress?.ToString(), Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua : null);
}
