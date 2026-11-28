namespace RoomMate.Domain.DTO.ResponseModel;

/// <summary>Kết quả gửi OTP: thời điểm hết hạn, thời điểm được gửi lại và số lần gửi còn lại.</summary>
public record OtpSentResponse(
    string Message,
    string Email,
    DateTime ExpiresAt,
    DateTime ResendAvailableAt,
    int SendsRemaining);

public record UserResponse(
    Guid Id,
    string Role,
    string Email,
    string FullName,
    string? Phone,
    string Language,
    bool IsVerified);

/// <summary>Xác minh thành công thì đăng nhập luôn (mục 3 của SRS).</summary>
public record AuthResponse(
    string Message,
    string AccessToken,
    DateTime AccessTokenExpiresAt,
    string RefreshToken,
    DateTime RefreshTokenExpiresAt,
    UserResponse User);

public record MessageResponse(string Message);
