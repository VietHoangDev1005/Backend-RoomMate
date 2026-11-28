namespace RoomMate.Domain.DTO.RequestModel;

/// <summary>FR-LIST-01: dãy trọ. Vị trí ghim theo vĩ độ/kinh độ; giờ đóng cửa dạng "HH:mm", để trống là giờ giấc tự do.</summary>
public record PropertyRequest(
    string? Name,
    string? AddressLine,
    int? WardId,
    double? Latitude,
    double? Longitude,
    long? ElectricityPrice,
    long? WaterPrice,
    string? WaterBillingType,
    long? InternetFee,
    string? InternetBillingType,
    long? TrashFee,
    string? TrashBillingType,
    long? ParkingFee,
    string? ParkingBillingType,
    string? CurfewTime,
    bool SharedWithLandlord,
    bool AllowPets);

/// <summary>Ảnh đã tải lên Cloudinary; ảnh đầu tiên trong danh sách là ảnh bìa.</summary>
public record RoomImageRequest(string? PublicId, string? Url);

/// <summary>FR-LIST-02: phòng (đồng thời là tin đăng). Status chỉ dùng khi tạo: Available hoặc AvailableSoon.</summary>
public record RoomRequest(
    string? Title,
    string? RoomCode,
    string? RoomType,
    decimal? AreaM2,
    short? Floor,
    short? MaxOccupants,
    string? GenderRestriction,
    long? MonthlyRent,
    long? Deposit,
    string? Description,
    List<RoomImageRequest>? Images,
    List<int>? AmenityIds,
    string? Status,
    DateOnly? AvailableFrom);

/// <summary>FR-LIST-04: cập nhật nhanh trạng thái phòng.</summary>
public record RoomStatusRequest(string? Status, DateOnly? AvailableFrom);
