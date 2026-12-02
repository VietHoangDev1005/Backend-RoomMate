namespace RoomMate.Domain.DTO.ResponseModel;

// BR-45: mọi response ở ghép không bao giờ có số điện thoại, email, ngày sinh; chỉ có tuổi (theo ngày Việt Nam, null nếu không khai).

public record RoommateCampusSummary(Guid Id, string SchoolName, string? SchoolShortName, string Name);

public record RoommateWardSummary(int Id, string Name, string ProvinceName);

/// <summary>FR-RM-01, FR-RM-02: hồ sơ của chính mình. IsSuspended: bị tạm ẩn do báo cáo (BR-36), chỉ Admin/Staff gỡ được.</summary>
public record MyRoommateProfileResponse(
    Guid UserId,
    bool IsActive,
    bool IsSuspended,
    RoommateCampusSummary? Campus,
    string ProvinceCode,
    string? ProvinceName,
    List<RoommateWardSummary> PreferredWards,
    long BudgetMin,
    long BudgetMax,
    DateOnly MoveInDate,
    string PreferredGender,
    string SleepSchedule,
    int Cleanliness,
    int NoiseTolerance,
    bool Smokes,
    bool HasPet,
    bool AcceptsPet,
    string GuestFrequency,
    string? Bio,
    bool HasRoom,
    Guid? RoomId,
    Guid? TenancyId,
    DateTime? DeactivatedAt,
    DateTime CreatedAt,
    DateTime UpdatedAt);

/// <summary>FR-RM-03: thẻ gợi ý. Score 0 - 100 (BR-43).</summary>
public record RoommateCardResponse(
    Guid UserId,
    string FullName,
    string? AvatarUrl,
    string? Gender,
    int? Age,
    RoommateCampusSummary? Campus,
    long BudgetMin,
    long BudgetMax,
    DateOnly MoveInDate,
    bool HasRoom,
    int Score);

/// <summary>
/// Một tiêu chí của điểm hợp nhau (bảng 12.5a). Criterion: SleepSchedule, Cleanliness, Smoking, Pets, NoiseTolerance,
/// GuestFrequency, Budget, MoveInDate. Points làm tròn 2 chữ số để hiển thị (điểm tổng tính trên giá trị chưa làm tròn).
/// </summary>
public record RoommateScoreLine(string Criterion, decimal Points, int MaxPoints, string MyValue, string TheirValue, bool IsSame);

/// <summary>
/// FR-RM-06: phòng của người "đã có phòng". RoomId có khi gắn tin đăng đang hiển thị (hoặc lượt thuê gắn với tin còn mở được);
/// TenancyId có khi gắn lượt thuê. Không có địa chỉ chi tiết của lượt thuê tự quản.
/// </summary>
public record RoommateRoomCard(
    Guid? RoomId,
    Guid? TenancyId,
    string Title,
    string? CoverImageUrl,
    long MonthlyRent,
    string? RoomType,
    decimal? AreaM2,
    string? WardName,
    string? ProvinceName);

/// <summary>FR-RM-04: hồ sơ công khai của người khác kèm điểm hợp nhau với mình và 8 dòng chi tiết.</summary>
public record RoommateDetailResponse(
    Guid UserId,
    string FullName,
    string? AvatarUrl,
    string? Gender,
    int? Age,
    RoommateCampusSummary? Campus,
    string ProvinceCode,
    string? ProvinceName,
    List<RoommateWardSummary> PreferredWards,
    long BudgetMin,
    long BudgetMax,
    DateOnly MoveInDate,
    string PreferredGender,
    string SleepSchedule,
    int Cleanliness,
    int NoiseTolerance,
    bool Smokes,
    bool HasPet,
    bool AcceptsPet,
    string GuestFrequency,
    string? Bio,
    bool HasRoom,
    RoommateRoomCard? Room,
    int Score,
    List<RoommateScoreLine> Breakdown,
    DateTime UpdatedAt);

/// <summary>FR-RM-05: lời mời đang chờ. User là người kia (người mời với hộp received, người nhận với hộp sent).</summary>
public record RoommateInvitationResponse(
    Guid ConversationId,
    RoommateCardResponse User,
    string? Message,
    DateTime ExpiresAt,
    DateTime CreatedAt);

/// <summary>Kết quả chấp nhận, từ chối, hủy lời mời. Chấp nhận xong mở chat bằng ConversationId (/api/conversations/{id}).</summary>
public record RoommateInvitationActionResponse(Guid ConversationId, string Status);

/// <summary>FR-RM-07: người mình đã ẩn khỏi gợi ý.</summary>
public record HiddenRoommateResponse(PersonSummary User, DateTime HiddenAt);
