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
