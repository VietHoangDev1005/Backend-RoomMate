namespace RoomMate.Domain.DTO.ResponseModel;

/// <summary>
/// Thẻ phòng trong kết quả tìm kiếm, tin đã lưu, lịch sử xem. IsFeatured: đang được đẩy tin (nhãn "Nổi bật").
/// Campus: khoảng cách và thời gian đi tới cơ sở trường đang lọc (null nếu không lọc theo trường).
/// </summary>
public record RoomCardResponse(
    Guid Id,
    string Title,
    string? CoverImageUrl,
    string RoomType,
    decimal AreaM2,
    long MonthlyRent,
    short MaxOccupants,
    string GenderRestriction,
    string Status,
    DateOnly? AvailableFrom,
    Guid PropertyId,
    string AddressLine,
    string WardName,
    string ProvinceName,
    double Latitude,
    double Longitude,
    decimal RatingAverage,
    int RatingCount,
    bool IsFeatured,
    DateTime UpdatedAt,
    CampusTravelResponse? Campus = null);

/// <summary>FR-SRCH-06: một pin trên bản đồ = một dãy trọ có phòng khớp bộ lọc, hiển thị giá thấp nhất. Client tự gom cụm khi thu nhỏ.</summary>
public record MapPinResponse(Guid PropertyId, string PropertyName, double Latitude, double Longitude, long MinRent, int RoomCount, bool HasFeatured);

/// <summary>Bảng giá và điều kiện của dãy trọ, áp dụng cho mọi phòng (BR-16).</summary>
public record PublicPropertyResponse(
    Guid Id, string Name, string AddressLine, int WardId, string WardName, string ProvinceCode, string ProvinceName,
    double Latitude, double Longitude, long ElectricityPrice, long WaterPrice, string WaterBillingType,
    long InternetFee, string InternetBillingType, long TrashFee, string TrashBillingType, long ParkingFee, string ParkingBillingType,
    string? CurfewTime, bool SharedWithLandlord, bool AllowPets);

/// <summary>FR-SRCH-07: thông tin chủ trọ công khai. Số điện thoại chỉ lấy qua nút Hiện số (BR-25).</summary>
public record PublicLandlordResponse(Guid Id, string FullName, string? AvatarUrl, DateTime JoinedAt, int ActiveListings, decimal RatingAverage, int RatingCount);

/// <summary>Khoảng cách và thời gian đi (ước tính) tới cơ sở trường trong 10 km (BR-22); thời gian null khi chưa tính xong (BR-24).</summary>
public record CampusTravelResponse(
    Guid CampusId, string SchoolName, string? SchoolShortName, string CampusName, int StraightLineMeters,
    int? WalkMinutes, int? BikeMinutes, int? MotorbikeMinutes);

public record RoomDetailResponse(
    Guid Id,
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
    List<AmenityResponse> Amenities,
    string Status,
    DateOnly? AvailableFrom,
    decimal RatingAverage,
    int RatingCount,
    bool IsFeatured,
    bool IsSaved,
    DateTime UpdatedAt,
    PublicPropertyResponse Property,
    PublicLandlordResponse Landlord,
    List<CampusTravelResponse> TravelTimes);

public record PhoneRevealResponse(string Phone);

public record CostLine(string Item, long Amount, string Note);

/// <summary>
/// FR-SRCH-09: ước tính chi phí một tháng theo cách tính hóa đơn (BR-56). PerPerson làm tròn lên tới 1.000 đ.
/// WaterAssumed: nước tính theo m³ mà người dùng không nhập số m³ nên dùng mức giả định.
/// </summary>
public record CostEstimateResponse(int Occupants, int ElectricityKwh, decimal WaterM3, bool WaterAssumed, List<CostLine> Lines, long Total, long PerPerson);

/// <summary>Tin đã lưu hoặc đã xem. IsAvailable = false: tin đã xóa, bị ẩn hoặc ngừng hiển thị ("Không còn hiển thị" - BR-37).</summary>
public record SavedRoomResponse(RoomCardResponse Room, bool IsAvailable, DateTime At);
