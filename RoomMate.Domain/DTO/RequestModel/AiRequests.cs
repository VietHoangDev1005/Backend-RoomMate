namespace RoomMate.Domain.DTO.RequestModel;

/// <summary>FR-AI-01: một câu tìm phòng bằng tiếng Việt hoặc tiếng Anh, tối đa 300 ký tự.</summary>
public record AiSearchRequest(string? Query);

/// <summary>
/// FR-AI-02: ảnh đồng hồ đã tải lên Cloudinary (client tải lên như ảnh chứng từ, rồi gửi lại đúng URL này khi nộp chỉ số).
/// MeterType: Electricity hoặc Water.
/// </summary>
public record MeterReadRequest(string? ImageUrl, string? MeterType);

/// <summary>
/// FR-AI-03: thông tin chủ trọ đang soạn (bản nháp có thể chưa lưu). PropertyId là dãy trọ của chính chủ trọ: lấy khu vực,
/// giờ giấc và trường gần từ dãy. Không nhận giá thuê, tiền cọc hay phí: mô tả không ghi số tiền, vì giá đổi sau khi đăng
/// (sửa tin, sửa dãy) thì mô tả sẽ sai; trang phòng đã có bảng giá luôn lấy giá mới nhất. Gọi lại để "Viết lại" ra bản khác.
/// </summary>
public record ListingDescriptionRequest(
    Guid? PropertyId,
    string? RoomType,
    decimal? AreaM2,
    short? Floor,
    short? MaxOccupants,
    string? GenderRestriction,
    List<int>? AmenityIds);
