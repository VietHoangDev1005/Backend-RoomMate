using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;

namespace RoomMate.Application.ServiceInterfaces;

/// <summary>Đánh giá phòng (FR-REV-01 đến FR-REV-03, BR-34, BR-35).</summary>
public interface IReviewService
{
    /// <summary>FR-REV-01: chỉ người đã xem phòng (lịch Đã diễn ra) hoặc đã từng ở phòng; mỗi người một đánh giá cho mỗi phòng.</summary>
    Task<ReviewResponse> CreateAsync(Guid userId, Guid roomId, ReviewRequest request, CancellationToken ct);

    /// <summary>FR-REV-03: tác giả sửa trong 7 ngày kể từ khi đăng.</summary>
    Task<ReviewResponse> UpdateAsync(Guid userId, Guid reviewId, ReviewRequest request, CancellationToken ct);

    /// <summary>FR-REV-03: chủ trọ của phòng trả lời một lần.</summary>
    Task<ReviewResponse> ReplyAsync(Guid landlordId, Guid reviewId, ReviewReplyRequest request, CancellationToken ct);

    /// <summary>FR-REV-02: điểm trung bình, phân bố số sao và danh sách đánh giá đang hiển thị (20 mỗi trang).</summary>
    Task<RoomReviewsResponse> GetForRoomAsync(Guid roomId, Guid? viewerId, int page, CancellationToken ct);

    /// <summary>BR-35: chỉ Admin ẩn hoặc hiện lại đánh giá; ghi audit_logs.</summary>
    Task<ReviewResponse> SetHiddenAsync(Guid adminId, Guid reviewId, bool hidden, string? reason, CancellationToken ct);
}
