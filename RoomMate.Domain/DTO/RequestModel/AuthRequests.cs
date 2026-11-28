namespace RoomMate.Domain.DTO.RequestModel;

/// <summary>FR-AUTH-01: đăng ký. Phone bắt buộc với Landlord, tùy chọn với Tenant.</summary>
public record RegisterRequest(
    string? Role,
    string? Email,
    string? Password,
    string? FullName,
    string? Phone,
    string? Language,
    bool AcceptTerms);

public record ResendOtpRequest(string? Email);

public record VerifyOtpRequest(string? Email, string? Code);

/// <summary>Thông tin thiết bị gửi request, lấy ở controller.</summary>
public record ClientInfo(string? IpAddress, string? DeviceInfo);

/// <summary>FR-AUTH-02: ô Tài khoản nhận email hoặc số điện thoại.</summary>
public record LoginRequest(string? Account, string? Password);

public record RefreshTokenRequest(string? RefreshToken);

/// <summary>FR-AUTH-03: gửi OTP đặt lại mật khẩu về email của tài khoản (nhập email hoặc số điện thoại).</summary>
public record ForgotPasswordRequest(string? Account);

public record ResetPasswordRequest(string? Account, string? Code, string? NewPassword);

/// <summary>FR-AUTH-04: đổi mật khẩu khi đã đăng nhập.</summary>
public record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);
