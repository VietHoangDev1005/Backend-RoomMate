using Microsoft.EntityFrameworkCore;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Domain.Entities;
using RoomMate.Domain.Enums;
using RoomMate.Infrastructure.DBContext;

namespace RoomMate.Infrastructure.Repositories;

public sealed class ReviewRepository(AppDbContext db) : IReviewRepository
{
    // Đánh giá của phòng đã xóa hoặc người viết đã xóa tài khoản vẫn đọc được (BR-08, BR-17: đánh giá cũ vẫn giữ).
    private IQueryable<Review> WithDetails() => db.Reviews.IgnoreQueryFilters()
        .Include(r => r.Reviewer)
        .Include(r => r.Room).ThenInclude(room => room.Property);

    public void Add(Review review) => db.Reviews.Add(review);

    public Task<Review?> GetAsync(Guid id, CancellationToken ct) => WithDetails().FirstOrDefaultAsync(r => r.Id == id, ct);

    public Task<Room?> GetRoomAsync(Guid roomId, CancellationToken ct) =>
        db.Rooms.Include(r => r.Property).FirstOrDefaultAsync(r => r.Id == roomId, ct);

    public async Task<bool> CanReviewAsync(Guid userId, Guid roomId, CancellationToken ct) =>
        await db.Appointments.AnyAsync(a => a.TenantId == userId && a.RoomId == roomId && a.Status == AppointmentStatus.Completed, ct)
        || await db.TenancyMembers.AnyAsync(m => m.UserId == userId && m.Tenancy.RoomId == roomId
            && (m.Status == TenancyMemberStatus.Active || m.Status == TenancyMemberStatus.Left), ct);

    public Task<bool> ExistsAsync(Guid userId, Guid roomId, CancellationToken ct) =>
        db.Reviews.AnyAsync(r => r.ReviewerId == userId && r.RoomId == roomId, ct);

    public async Task<(List<Review> Reviews, int Total)> GetVisibleAsync(Guid roomId, int page, int pageSize, CancellationToken ct)
    {
        var visible = WithDetails().Where(r => r.RoomId == roomId && !r.IsHidden);
        var total = await visible.CountAsync(ct);
        var reviews = await visible.AsNoTracking().OrderByDescending(r => r.CreatedAt).ThenBy(r => r.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return (reviews, total);
    }

    public Task<Dictionary<int, int>> GetDistributionAsync(Guid roomId, CancellationToken ct) =>
        db.Reviews.Where(r => r.RoomId == roomId && !r.IsHidden)
            .GroupBy(r => r.Rating)
            .ToDictionaryAsync(g => (int)g.Key, g => g.Count(), ct);

    public Task RefreshRoomRatingAsync(Guid roomId, CancellationToken ct) =>
        // Một câu UPDATE: không đọc rồi ghi nên hai đánh giá gửi cùng lúc không làm lệch điểm trung bình.
        db.Database.ExecuteSqlAsync($"""
            UPDATE rooms r SET
                rating_count = s.cnt,
                rating_average = CASE WHEN s.cnt = 0 THEN 0 ELSE round(s.total::numeric / s.cnt, 1) END
            FROM (SELECT count(*)::int AS cnt, coalesce(sum(rating), 0) AS total
                  FROM reviews WHERE room_id = {roomId} AND NOT is_hidden) s
            WHERE r.id = {roomId}
            """, ct);
}
