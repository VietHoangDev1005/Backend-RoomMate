using RoomMate.Domain.Entities;

namespace RoomMate.Application.RepositoryInterfaces;

/// <summary>Lượt AI, cache tìm kiếm AI và log trên bảng external_logs (BR-70, BR-74, FR-AI-04).</summary>
public interface IAiRepository
{
    /// <summary>Số lượt đã trừ (counted_toward_quota) của tính năng từ <paramref name="since"/>, theo người dùng.</summary>
    Task<int> CountByUserAsync(string feature, Guid userId, DateTime since, CancellationToken ct);

    Task<int> CountByDeviceAsync(string feature, string deviceId, DateTime since, CancellationToken ct);

    Task<int> CountByIpAsync(string feature, string ipAddress, DateTime since, CancellationToken ct);

    /// <summary>Số request đã gửi tới Gemini từ <paramref name="since"/> (thành công tính lượt hoặc lỗi), cho hạn mức gói miễn phí.</summary>
    Task<int> CountGeminiRequestsAsync(DateTime since, CancellationToken ct);

    /// <summary>BR-74: kết quả của lần gọi Gemini thành công mới nhất cùng query_hash từ <paramref name="since"/>.</summary>
    Task<string?> FindCachedSearchAsync(string queryHash, DateTime since, CancellationToken ct);

    void AddLog(ExternalLog log);
}
