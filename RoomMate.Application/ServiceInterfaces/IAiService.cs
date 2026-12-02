using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;

namespace RoomMate.Application.ServiceInterfaces;

/// <summary>Người gọi tính năng AI: UserId (đã đăng nhập) hoặc DeviceId + IP (Khách) để đếm lượt (BR-70).</summary>
public record AiCaller(Guid? UserId, string? DeviceId, string? IpAddress);

/// <summary>
/// FR-AI: mọi lời gọi Gemini đi qua đây (đếm lượt BR-70, log FR-AI-04, cache BR-74, chuyển sang cách làm thường BR-73).
/// AI chỉ đề xuất, không lưu hay áp dụng gì (BR-71).
/// </summary>
public interface IAiService
{
    /// <summary>FR-AI-01. Không ném lỗi khi Gemini lỗi: trả Source = Keyword.</summary>
    Task<AiSearchResponse> ParseSearchAsync(AiCaller caller, AiSearchRequest request, CancellationToken ct);

    /// <summary>FR-AI-02. Không ném lỗi khi Gemini lỗi: Reading = null để người dùng nhập tay.</summary>
    Task<MeterReadResponse> ReadMeterAsync(Guid userId, MeterReadRequest request, CancellationToken ct);

    /// <summary>FR-AI-03. Gemini lỗi thì 503 AI_UNAVAILABLE ("Tạm thời không khả dụng"), không trừ lượt.</summary>
    Task<ListingDescriptionResponse> WriteDescriptionAsync(Guid landlordId, ListingDescriptionRequest request, CancellationToken ct);
}

/// <summary>
/// Một lần gọi Gemini generateContent. ResponseSchema: OpenAPI schema của JSON cần trả về.
/// ImageUrl: ảnh https tải về rồi gửi kèm (bên gọi đã kiểm tra nguồn ảnh).
/// </summary>
public record GeminiRequest(string SystemInstruction, string UserText, object ResponseSchema, double Temperature, string? ImageUrl = null);

/// <summary>Text: JSON Gemini trả về. Model: model đã trả lời (model chính hoặc dự phòng). LatencyMs: tổng thời gian chờ.</summary>
public record GeminiReply(string Text, string Model, int? InputTokens, int? OutputTokens, int LatencyMs);

/// <summary>Lớp gọi HTTP tới Gemini API. Lỗi, quá thời gian hoặc hết hạn mức đều ném AppException 503 với mã AI_*.</summary>
public interface IGeminiClient
{
    bool IsConfigured { get; }

    /// <summary>Model chính (để ghi log khi lời gọi lỗi).</summary>
    string Model { get; }

    Task<GeminiReply> GenerateAsync(GeminiRequest request, CancellationToken ct);
}
