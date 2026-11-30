namespace RoomMate.Domain.DTO.ResponseModel;

public record ProvinceResponse(string Code, string Name, string Kind);

public record WardResponse(int Id, string Code, string Name, string Kind);

/// <summary>
/// Xã/phường kèm trạng thái sáp nhập. RetiredAt khác null: xã/phường không còn trong danh mục; CurrentWard là xã/phường hiện hành
/// đã tiếp nhận nó (đi hết chuỗi sáp nhập), null nếu chưa xác định được.
/// </summary>
public record WardDetailResponse(
    int Id, string Code, string Name, string Kind, string ProvinceCode, string ProvinceName, string ProvinceKind,
    DateTime? RetiredAt, int? ReplacedById, WardDetailResponse? CurrentWard);

public record AmenityResponse(int Id, string Code, string Name, string? Icon);

public record PropertyResponse(
    Guid Id,
    string Name,
    string AddressLine,
    int WardId,
    string WardName,
    string ProvinceCode,
    string ProvinceName,
    bool WardIsRetired,
    double Latitude,
    double Longitude,
    long ElectricityPrice,
    long WaterPrice,
    string WaterBillingType,
    long InternetFee,
    string InternetBillingType,
    long TrashFee,
    string TrashBillingType,
    long ParkingFee,
    string ParkingBillingType,
    string? CurfewTime,
    bool SharedWithLandlord,
    bool AllowPets,
    int RoomCount,
    DateTime CreatedAt,
    DateTime UpdatedAt);

public record RoomImageResponse(string PublicId, string Url);

/// <summary>Phòng nhìn từ phía chủ trọ: có trạng thái duyệt và lý do từ chối (FR-LIST-03).</summary>
public record RoomResponse(
    Guid Id,
    Guid PropertyId,
    string PropertyName,
    string Title,
    string? RoomCode,
    string RoomType,
    decimal AreaM2,
    short? Floor,
    short MaxOccupants,
    string GenderRestriction,
    long MonthlyRent,
    long Deposit,
    string Description,
    List<RoomImageResponse> Images,
    List<int> AmenityIds,
    string Status,
    DateOnly? AvailableFrom,
    string ApprovalStatus,
    List<string> RejectionReasons,
    string? RejectionNote,
    DateTime SubmittedAt,
    DateTime? ReviewedAt,
    DateTime LastConfirmedAt,
    decimal RatingAverage,
    int RatingCount,
    DateTime? BoostEndsAt,
    DateTime CreatedAt,
    DateTime UpdatedAt);

/// <summary>
/// FR-LIST-08: thống kê một phòng trong 7 và 30 ngày tính lùi từ <c>GeneratedAt</c> (không gồm đúng mốc đầu).
/// Views: lượt xem đã lọc theo BR-26; PhoneReveals: mỗi lần bấm Hiện số (BR-25); Saves: lượt lưu còn giữ, của tài khoản chưa xóa;
/// Chats: cuộc chat hỏi phòng mới bắt đầu; Appointments: lịch xem phòng mới đặt (mọi trạng thái).
/// </summary>
public record RoomStatsResponse(Guid RoomId, DateTime GeneratedAt, RoomStatsPeriod Last7Days, RoomStatsPeriod Last30Days, int TotalSaves);

public record RoomStatsPeriod(int Views, int PhoneReveals, int Saves, int Chats, int Appointments);
