namespace RoomMate.Domain.DTO.ResponseModel;

public record CampusSummary(Guid Id, string Name, string SchoolName, string? SchoolShortName);

/// <summary>FR-AUTH-06: hồ sơ của chính người dùng.</summary>
public record ProfileResponse(
    Guid Id,
    string Role,
    string Email,
    string FullName,
    string? Phone,
    string? AvatarUrl,
    string? Gender,
    DateOnly? DateOfBirth,
    string Language,
    CampusSummary? Campus,
    bool HasPayoutAccount,
    DateTime CreatedAt);

public record PayoutAccountResponse(string BankBin, string BankName, string AccountNumber, string AccountName);
