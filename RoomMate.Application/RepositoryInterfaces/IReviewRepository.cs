using RoomMate.Domain.Entities;

namespace RoomMate.Application.RepositoryInterfaces;

/// <summary>Đánh giá phòng (FR-REV, BR-34, BR-35). Mọi Review trả về đều kèm Reviewer và Room.Property.</summary>
public interface IReviewRepository
{
    void Add(Review review);

    /// <summary>Tracked, để sửa, trả lời, ẩn.</summary>
    Task<Review?> GetAsync(Guid id, CancellationToken ct);

    /// <summary>Phòng chưa xóa, kèm Property (để biết chủ trọ).</summary>
    Task<Room?> GetRoomAsync(Guid roomId, CancellationToken ct);

    /// <summary>BR-34: có lịch xem phòng này ở trạng thái Đã diễn ra, hoặc đã từng là thành viên (đang ở hoặc đã rời) một lượt thuê của phòng.</summary>
    Task<bool> CanReviewAsync(Guid userId, Guid roomId, CancellationToken ct);

    Task<bool> ExistsAsync(Guid userId, Guid roomId, CancellationToken ct);

    /// <summary>Đánh giá đang hiển thị của phòng, mới nhất trước.</summary>
    Task<(List<Review> Reviews, int Total)> GetVisibleAsync(Guid roomId, int page, int pageSize, CancellationToken ct);

    /// <summary>Số đánh giá đang hiển thị theo từng mức sao.</summary>
    Task<Dictionary<int, int>> GetDistributionAsync(Guid roomId, CancellationToken ct);

    /// <summary>BR-35: tính lại rooms.rating_average (làm tròn 1 chữ số) và rating_count từ các đánh giá đang hiển thị.</summary>
    Task RefreshRoomRatingAsync(Guid roomId, CancellationToken ct);
}
