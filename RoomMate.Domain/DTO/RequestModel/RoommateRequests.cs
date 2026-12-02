namespace RoomMate.Domain.DTO.RequestModel;

/// <summary>
/// FR-RM-01, FR-RM-06: tạo hoặc sửa hồ sơ ở ghép. Phải có CampusId hoặc ít nhất một xã/phường (tối đa 5, cùng một tỉnh với trường).
/// Ngân sách 500.000 - 20.000.000 đ (BR-40). PreferredGender: Any, Male, Female. SleepSchedule: Early, Normal, Late.
/// GuestFrequency: Rarely, Sometimes, Often. Cleanliness, NoiseTolerance: 1 - 5. Bio tối đa 1.000 ký tự.
/// "Đã có phòng": gắn tối đa một trong RoomId (tin đang hiển thị) hoặc TenancyId (lượt thuê mình đang ở).
/// Mã tỉnh do server suy ra từ trường hoặc xã/phường.
/// </summary>
public record RoommateProfileRequest(
    Guid? CampusId,
    List<int>? PreferredWardIds,
    long? BudgetMin,
    long? BudgetMax,
    DateOnly? MoveInDate,
    string? PreferredGender,
    string? SleepSchedule,
    int? Cleanliness,
    int? NoiseTolerance,
    bool? Smokes,
    bool? HasPet,
    bool? AcceptsPet,
    string? GuestFrequency,
    string? Bio,
    Guid? RoomId,
    Guid? TenancyId);

/// <summary>FR-RM-02: bật hoặc tắt hồ sơ.</summary>
public record RoommateActiveRequest(bool? IsActive);

/// <summary>FR-RM-05: lời nhắn kèm lời mời, tùy chọn, tối đa 500 ký tự.</summary>
public record RoommateInvitationRequest(string? Message);

/// <summary>FR-RM-03: bộ lọc thêm của danh sách gợi ý (ngoài lọc cứng BR-42).</summary>
public record RoommateSuggestionQuery(Guid? CampusId, long? BudgetMin, long? BudgetMax, bool? HasRoom, int Page = 1);
