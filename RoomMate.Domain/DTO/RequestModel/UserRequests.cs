namespace RoomMate.Domain.DTO.RequestModel;

/// <summary>FR-AUTH-06: thay toàn bộ hồ sơ. CampusId chỉ dành cho Người thuê.</summary>
public record UpdateProfileRequest(
    string? FullName,
    string? Phone,
    string? AvatarUrl,
    string? Gender,
    DateOnly? DateOfBirth,
    string? Language,
    Guid? CampusId);

/// <summary>FR-AUTH-07: tài khoản nhận tiền để sinh mã VietQR.</summary>
public record PayoutAccountRequest(string? BankBin, string? BankName, string? AccountNumber, string? AccountName);

/// <summary>FR-AUTH-08: đổi email; nhập lại mật khẩu để xác nhận chủ tài khoản.</summary>
public record ChangeEmailRequest(string? NewEmail, string? CurrentPassword);

public record VerifyChangeEmailRequest(string? NewEmail, string? Code);

/// <summary>FR-AUTH-09: xóa tài khoản; nhập lại mật khẩu để xác nhận.</summary>
public record DeleteAccountRequest(string? Password);
