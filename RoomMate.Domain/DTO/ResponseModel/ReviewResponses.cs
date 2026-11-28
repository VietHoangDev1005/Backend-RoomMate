namespace RoomMate.Domain.DTO.ResponseModel;

/// <summary>Một đánh giá. CanEdit: người xem là tác giả và còn trong 7 ngày (BR-35).</summary>
public record ReviewResponse(
    Guid Id,
    Guid RoomId,
    PersonSummary Reviewer,
    short Rating,
    string Comment,
    string? LandlordReply,
    DateTime? LandlordRepliedAt,
    bool IsHidden,
    string? HiddenReason,
    bool CanEdit,
    DateTime CreatedAt,
    DateTime UpdatedAt);

/// <summary>FR-REV-02: điểm trung bình (1 chữ số thập phân), số đánh giá và số đánh giá theo từng mức 1-5 sao.</summary>
public record ReviewSummaryResponse(decimal Average, int Count, Dictionary<int, int> Distribution);

public record RoomReviewsResponse(ReviewSummaryResponse Summary, PagedResponse<ReviewResponse> Reviews);
