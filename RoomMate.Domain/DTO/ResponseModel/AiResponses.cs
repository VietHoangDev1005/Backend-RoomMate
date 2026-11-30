using RoomMate.Domain.DTO.RequestModel;

namespace RoomMate.Domain.DTO.ResponseModel;

/// <summary>
/// FR-AI-01. Filters là bộ lọc để hiện thành chip; người dùng sửa rồi gọi GET /api/rooms với đúng các trường này (BR-71).
/// Source: Ai (vừa gọi Gemini), Cache (câu trùng trong 30 ngày, không trừ lượt - BR-74), Keyword (AI lỗi: tìm từ khóa với nguyên câu - BR-73).
/// SchoolName: tên trường AI đọc được. CampusOptions: các cơ sở khớp tên đó; có đúng một thì đã điền sẵn CampusId,
/// nhiều hơn thì app hỏi người dùng chọn (khi đó bộ lọc theo trường chưa được áp dụng).
/// RemainingToday: lượt AI còn lại hôm nay (Khách: theo thiết bị).
/// </summary>
public record AiSearchResponse(
    string Source,
    RoomSearchRequest Filters,
    string? SchoolName,
    List<CampusSummary> CampusOptions,
    int RemainingToday);

/// <summary>
/// FR-AI-02. Reading null nghĩa là người dùng tự nhập (AI không đọc rõ hoặc AI lỗi); Message nói lý do.
/// Số chỉ được điền sẵn, người dùng vẫn phải bấm xác nhận khi nộp chỉ số (BR-71).
/// </summary>
public record MeterReadResponse(int? Reading, double? Confidence, string? Message, int RemainingToday);

/// <summary>FR-AI-03: bản nháp tiếng Anh 100–300 từ để chủ trọ sửa trong ô soạn thảo (BR-71, BR-75).</summary>
public record ListingDescriptionResponse(string Description, int RemainingToday);
