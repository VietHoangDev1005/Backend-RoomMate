namespace RoomMate.Domain.DTO.RequestModel;

/// <summary>
/// FR-SRCH-01, 02, 04, 05: tìm phòng (query string). Sort: newest (mặc định), price_asc, price_desc, rating.
/// AmenityIds: phòng phải có đủ mọi tiện ích đã chọn.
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

    public string? Sort { get; set; }

    public int Page { get; set; } = 1;
}
