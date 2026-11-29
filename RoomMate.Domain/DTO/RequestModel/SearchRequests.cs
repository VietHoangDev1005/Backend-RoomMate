namespace RoomMate.Domain.DTO.RequestModel;

/// <summary>
/// FR-SRCH-01 đến 06: tìm phòng (query string). Sort: newest (mặc định), price_asc, price_desc, rating, nearest (cần CampusId).
/// AmenityIds: phòng phải có đủ mọi tiện ích đã chọn.
/// Cơ sở trường (FR-SRCH-03): CampusId kèm RadiusKm (1, 2, 3, 5, 10) hoặc MaxMinutes (10, 15, 20, 30) + TravelMode (walk, bike, motorbike).
/// Vùng bản đồ (FR-SRCH-06, nút "Tìm trong khu vực này"): North, South, East, West (độ), gửi đủ cả bốn.
/// </summary>
public class RoomSearchRequest
{
    public string? Q { get; set; }

    public string? ProvinceCode { get; set; }

    public int? WardId { get; set; }

    public long? MinRent { get; set; }

    public long? MaxRent { get; set; }

    public decimal? MinArea { get; set; }

    public decimal? MaxArea { get; set; }

    public List<string>? RoomTypes { get; set; }

    public List<int>? AmenityIds { get; set; }

    /// <summary>Số người sẽ ở: chỉ lấy phòng có số người ở tối đa từ con số này trở lên.</summary>
    public short? Occupants { get; set; }

    /// <summary>Male hoặc Female: lấy phòng cho phép giới tính đó (kể cả phòng không giới hạn).</summary>
    public string? Gender { get; set; }

    /// <summary>true: chỉ phòng giờ giấc tự do (không có giờ đóng cửa).</summary>
    public bool? NoCurfew { get; set; }

    /// <summary>true: chỉ phòng không chung chủ.</summary>
    public bool? NotSharedWithLandlord { get; set; }

    public bool? AllowPets { get; set; }

    public Guid? CampusId { get; set; }

    public int? RadiusKm { get; set; }

    public int? MaxMinutes { get; set; }

    public string? TravelMode { get; set; }

    public double? North { get; set; }

    public double? South { get; set; }

    public double? East { get; set; }

    public double? West { get; set; }

    public string? Sort { get; set; }

    public int Page { get; set; } = 1;
}
