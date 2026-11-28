namespace RoomMate.Domain.DTO.RequestModel;

/// <summary>FR-REV-01, BR-34: 1-5 sao, bình luận 10-1.000 ký tự.</summary>
public record ReviewRequest(short? Rating, string? Comment);

/// <summary>FR-REV-03, BR-35: chủ trọ trả lời một lần, 1-1.000 ký tự.</summary>
public record ReviewReplyRequest(string? Reply);

/// <summary>BR-35: Admin ẩn đánh giá vi phạm, bắt buộc có lý do.</summary>
public record HideReviewRequest(string? Reason);
