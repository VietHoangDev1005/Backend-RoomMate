using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Application.Validators;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;
using RoomMate.Domain.Entities;
using RoomMate.Domain.Enums;
using RoomMate.Domain.Exceptions;

namespace RoomMate.Application.Services;

/// <summary>FR-REV-01 đến FR-REV-03, BR-34, BR-35. Mỗi thay đổi ảnh hưởng điểm thì tính lại rooms.rating_average / rating_count.</summary>
public sealed class ReviewService(
    IReviewRepository reviews,
    IUserRepository users,
    IAuditLogRepository audit,
    INotificationService notifications,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : IReviewService
{
    public const int PageSize = 20;

    /// <summary>BR-35.</summary>
    public static readonly TimeSpan EditWindow = TimeSpan.FromDays(7);

    public async Task<ReviewResponse> CreateAsync(Guid userId, Guid roomId, ReviewRequest request, CancellationToken ct)
    {
        await EnsureActiveAsync(userId, ct);
        var (rating, comment) = ReviewValidator.Validate(request);
        var room = await reviews.GetRoomAsync(roomId, ct) ?? throw new AppException(404, "ROOM_NOT_FOUND", "Room not found.");
        if (!await reviews.CanReviewAsync(userId, room.Id, ct))
            throw new AppException(403, "REVIEW_NOT_ALLOWED", "You can review a room after a completed viewing or after living in it.");
        if (await reviews.ExistsAsync(userId, room.Id, ct))
            throw new AppException(409, "REVIEW_EXISTS", "You have already reviewed this room. Edit your review instead.");

        var now = Now();
        var review = new Review
        {
            Id = Guid.CreateVersion7(), RoomId = room.Id, ReviewerId = userId, Rating = rating, Comment = comment,
            CreatedAt = now, UpdatedAt = now,
        };
        reviews.Add(review);
        // Gửi trùng cùng lúc: ràng buộc ux_reviews_room_reviewer chặn bản thứ hai (409 qua ExceptionMiddleware).
        await unitOfWork.SaveChangesAsync(ct);
        await reviews.RefreshRoomRatingAsync(room.Id, ct);
        var created = await FindAsync(review.Id, ct);
        await notifications.NotifyAsync(room.Property.LandlordId, NotificationType.ReviewReceived,
            new Dictionary<string, string> { ["room"] = room.Title, ["name"] = created.Reviewer.FullName, ["rating"] = rating.ToString() },
            Data(created), ct);
        return ToResponse(created, userId);
    }

    public async Task<ReviewResponse> UpdateAsync(Guid userId, Guid reviewId, ReviewRequest request, CancellationToken ct)
    {
        var (rating, comment) = ReviewValidator.Validate(request);
        var review = await FindAsync(reviewId, ct);
        if (review.ReviewerId != userId) throw NotFound();
        if (Now() - review.CreatedAt > EditWindow)
            throw new AppException(409, "REVIEW_EDIT_EXPIRED", "Reviews can only be edited within 7 days of posting.");

        review.Rating = rating;
        review.Comment = comment;
        review.UpdatedAt = Now();
        await unitOfWork.SaveChangesAsync(ct);
        await reviews.RefreshRoomRatingAsync(review.RoomId, ct);
        return ToResponse(review, userId);
    }

    public async Task<ReviewResponse> ReplyAsync(Guid landlordId, Guid reviewId, ReviewReplyRequest request, CancellationToken ct)
    {
        var reply = ReviewValidator.ValidateText(request.Reply, "reply", ReviewValidator.MaxReply);
        var review = await FindAsync(reviewId, ct);
        if (review.Room.Property.LandlordId != landlordId) throw NotFound();
        if (review.LandlordReply is not null)
            throw new AppException(409, "REVIEW_ALREADY_REPLIED", "You have already replied to this review.");

        review.LandlordReply = reply;
        review.LandlordRepliedAt = Now();
        review.UpdatedAt = Now();
        await unitOfWork.SaveChangesAsync(ct);
        await notifications.NotifyAsync(review.ReviewerId, NotificationType.ReviewReplied,
            new Dictionary<string, string> { ["room"] = review.Room.Title }, Data(review), ct);
        return ToResponse(review, landlordId);
    }

    public async Task<RoomReviewsResponse> GetForRoomAsync(Guid roomId, Guid? viewerId, int page, CancellationToken ct)
    {
        page = Math.Max(1, page);
        var (items, total) = await reviews.GetVisibleAsync(roomId, page, PageSize, ct);
        var distribution = await reviews.GetDistributionAsync(roomId, ct);
        var counts = Enumerable.Range(1, 5).ToDictionary(star => star, star => distribution.GetValueOrDefault(star));
        var count = counts.Values.Sum();
        var average = count == 0 ? 0m : Math.Round((decimal)counts.Sum(c => c.Key * c.Value) / count, 1, MidpointRounding.AwayFromZero);
        return new RoomReviewsResponse(
            new ReviewSummaryResponse(average, count, counts),
            new PagedResponse<ReviewResponse>(items.Select(r => ToResponse(r, viewerId)).ToList(), page, PageSize, total));
    }

    public async Task<ReviewResponse> SetHiddenAsync(Guid adminId, Guid reviewId, bool hidden, string? reason, CancellationToken ct)
    {
        var text = hidden ? ReviewValidator.ValidateText(reason, "reason", 500) : null;
        var review = await FindAsync(reviewId, ct);
        review.IsHidden = hidden;
        review.HiddenReason = text;
        review.UpdatedAt = Now();
        audit.Add(new AuditLog
        {
            ActorId = adminId, Action = hidden ? AuditAction.HideReview : AuditAction.ShowReview,
            TargetType = AuditTarget.Review, TargetId = review.Id.ToString(), Reason = text, CreatedAt = Now(),
        });
        await unitOfWork.SaveChangesAsync(ct);
        await reviews.RefreshRoomRatingAsync(review.RoomId, ct);
        return ToResponse(review, adminId);
    }

    // ----- Hỗ trợ -----

    private async Task EnsureActiveAsync(Guid userId, CancellationToken ct)
    {
        var user = await users.GetByIdAsync(userId, ct) ?? throw new AppException(401, "UNAUTHORIZED", "Please sign in again.");
        if (user.Status == UserStatus.Locked)
            throw new AppException(403, "ACCOUNT_LOCKED", $"Your account has been locked. Reason: {user.LockReason}");
    }

    private async Task<Review> FindAsync(Guid id, CancellationToken ct) => await reviews.GetAsync(id, ct) ?? throw NotFound();

    private static AppException NotFound() => new(404, "REVIEW_NOT_FOUND", "Review not found.");

    private static Dictionary<string, string> Data(Review r) =>
        new() { ["reviewId"] = r.Id.ToString(), ["roomId"] = r.RoomId.ToString() };

    private DateTime Now() => timeProvider.GetUtcNow().UtcDateTime;

    private ReviewResponse ToResponse(Review r, Guid? viewerId)
    {
        // BR-08: người viết đã xóa tài khoản thì hiện "Deleted user".
        var name = r.Reviewer.DeletedAt is null ? r.Reviewer.FullName : UserService.DeletedUserName;
        return new ReviewResponse(
            r.Id, r.RoomId, new PersonSummary(r.ReviewerId, name, r.Reviewer.DeletedAt is null ? r.Reviewer.AvatarUrl : null),
            r.Rating, r.Comment, r.LandlordReply, r.LandlordRepliedAt, r.IsHidden, r.HiddenReason,
            viewerId == r.ReviewerId && Now() - r.CreatedAt <= EditWindow, r.CreatedAt, r.UpdatedAt);
    }
}
