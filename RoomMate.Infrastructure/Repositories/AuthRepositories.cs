using Microsoft.EntityFrameworkCore;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.Entities;
using RoomMate.Domain.Enums;
using RoomMate.Infrastructure.DBContext;

namespace RoomMate.Infrastructure.Repositories;

public sealed class UserRepository(AppDbContext db) : IUserRepository
{
    // Cột email kiểu citext nên so sánh bằng "=" đã không phân biệt hoa thường.
    public Task<User?> GetByEmailAsync(string email, CancellationToken ct) =>
        db.Users.FirstOrDefaultAsync(u => u.Email == email, ct);

    public Task<User?> GetByPhoneAsync(string phone, CancellationToken ct) =>
        db.Users.FirstOrDefaultAsync(u => u.Phone == phone, ct);

    public Task<User?> GetByExternalIdAsync(string provider, string providerUserId, CancellationToken ct) =>
        provider == ExternalLoginProvider.Google
            ? db.Users.FirstOrDefaultAsync(u => u.GoogleId == providerUserId, ct)
            : db.Users.FirstOrDefaultAsync(u => u.FacebookId == providerUserId, ct);

    public Task<User?> GetByIdAsync(Guid id, CancellationToken ct) =>
        db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);

    public async Task<int?> TryReserveLoginAttemptAsync(Guid userId, DateTime now, int maxAttempts, CancellationToken ct) =>
        (await db.Database.SqlQuery<int>($"""
            UPDATE users SET failed_login_count = failed_login_count + 1
            WHERE id = {userId} AND failed_login_count < {maxAttempts}
              AND (login_locked_until IS NULL OR login_locked_until <= {now})
            RETURNING failed_login_count AS "Value"
            """).ToListAsync(ct)).Cast<int?>().FirstOrDefault();

    public Task LockLoginAsync(Guid userId, DateTime until, CancellationToken ct) =>
        db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(s => s
            .SetProperty(u => u.FailedLoginCount, 0)
            .SetProperty(u => u.LoginLockedUntil, until), ct);

    public Task ResetLoginAttemptsAsync(Guid userId, DateTime now, CancellationToken ct) =>
        db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(s => s
            .SetProperty(u => u.FailedLoginCount, 0)
            .SetProperty(u => u.LoginLockedUntil, (DateTime?)null)
            .SetProperty(u => u.LastLoginAt, now), ct);

    public Task<bool> IsPhoneTakenAsync(string phone, Guid? exceptUserId, CancellationToken ct) =>
        db.Users.AnyAsync(u => u.Phone == phone && u.Id != exceptUserId, ct);

    public Task<bool> IsRecentlyDeletedAsync(string email, string? phone, DateTime since, CancellationToken ct) =>
        db.Users.IgnoreQueryFilters()
            .AnyAsync(u => u.DeletedAt != null && u.DeletedAt > since && (u.Email == email || (phone != null && u.Phone == phone)), ct);

    public void Add(User user) => db.Users.Add(user);

    public void Remove(User user) => db.Users.Remove(user);

    public Task<bool> HasActiveTenancyAsync(Guid userId, CancellationToken ct) =>
        db.Tenancies.AnyAsync(t => t.Status == TenancyStatus.Active
            && (t.LandlordId == userId || t.TenancyMembers.Any(m => m.UserId == userId && m.Status == TenancyMemberStatus.Active)), ct);

    public async Task<bool> HasOutstandingBalanceAsync(Guid userId, CancellationToken ct) =>
        (await db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM (
                SELECT m.tenancy_id, sum(x.amount) AS balance
                FROM tenancy_members m
                JOIN (
                    SELECT e.paid_by_member_id AS member_id, e.amount FROM shared_expenses e
                    WHERE e.status = 'Confirmed' AND e.deleted_at IS NULL
                    UNION ALL
                    SELECT s.member_id, -s.amount FROM expense_shares s
                    JOIN shared_expenses e ON e.id = s.expense_id
                    WHERE e.status = 'Confirmed' AND e.deleted_at IS NULL
                ) x ON x.member_id = m.id
                WHERE m.user_id = {userId}
                GROUP BY m.tenancy_id
                HAVING sum(x.amount) <> 0
            ) t
            """).ToListAsync(ct)).Single() > 0;

    public Task DeactivateRoommateProfileAsync(Guid userId, DateTime now, CancellationToken ct) =>
        db.RoommateProfiles.Where(p => p.UserId == userId && p.IsActive).ExecuteUpdateAsync(s => s
            .SetProperty(p => p.IsActive, false)
            .SetProperty(p => p.DeactivatedAt, now), ct);

    public Task<int> DeleteUnverifiedCreatedBeforeAsync(DateTime createdBefore, CancellationToken ct) =>
        db.Users.Where(u => !u.IsVerified && u.CreatedAt < createdBefore).ExecuteDeleteAsync(ct);
}

public sealed class CampusRepository(AppDbContext db) : ICampusRepository
{
    public Task<Campus?> GetVisibleAsync(Guid id, CancellationToken ct) => db.Campuses.FirstOrDefaultAsync(c => c.Id == id && !c.IsHidden, ct);

    public Task<Campus?> GetAsync(Guid id, CancellationToken ct) => db.Campuses.FirstOrDefaultAsync(c => c.Id == id, ct);

    public Task<Campus?> GetWithWardAsync(Guid id, CancellationToken ct) =>
        db.Campuses.Include(c => c.Ward).FirstOrDefaultAsync(c => c.Id == id, ct);

    public Task<List<Campus>> SearchAsync(string? query, bool includeHidden, CancellationToken ct)
    {
        var campuses = db.Campuses.AsNoTracking().Include(c => c.Ward).Where(c => includeHidden || !c.IsHidden);
        if (!string.IsNullOrWhiteSpace(query))
        {
            // Dùng cùng hàm f_unaccent với index trigram của schema để gõ không dấu vẫn khớp.
            var pattern = AppDbContext.ContainsPattern(query);
            campuses = campuses.Where(c =>
                EF.Functions.ILike(AppDbContext.Unaccent(c.SchoolName.ToLower()), AppDbContext.Unaccent(pattern))
                || EF.Functions.ILike(AppDbContext.Unaccent((c.SchoolShortName ?? "").ToLower()), AppDbContext.Unaccent(pattern))
                || EF.Functions.ILike(AppDbContext.Unaccent(c.Name.ToLower()), AppDbContext.Unaccent(pattern)));
        }

        return campuses.OrderBy(c => c.SchoolName).ThenBy(c => c.Name).ToListAsync(ct);
    }

    public async Task<List<Campus>> MatchSchoolAsync(string schoolName, int limit, CancellationToken ct)
    {
        // word_similarity: tên AI đọc được ("Bách Khoa") nằm trọn trong tên đầy đủ ("Đại học Bách khoa Hà Nội") cho điểm 1.
        // Tên viết tắt ("UEH") phải gần như trùng hẳn để không khớp nhầm trường khác.
        var scores = await db.Database.SqlQuery<CampusScore>($"""
            SELECT c.id AS "Id",
                   greatest(word_similarity(q.v, public.f_unaccent(lower(c.school_name))),
                            CASE WHEN public.f_unaccent(lower(coalesce(c.school_short_name, ''))) = q.v THEN 1
                                 ELSE similarity(q.v, public.f_unaccent(lower(coalesce(c.school_short_name, '')))) END) AS "Score"
            FROM campuses c, (SELECT public.f_unaccent(lower({schoolName.Trim()})) AS v) q
            WHERE NOT c.is_hidden
            """).Where(x => x.Score >= 0.6).OrderByDescending(x => x.Score).Take(limit * 3).ToListAsync(ct);
        if (scores.Count == 0) return [];

        // Chỉ giữ nhóm khớp tốt nhất: "Bách Khoa" khớp cả Bách khoa Hà Nội lẫn Bách khoa TP.HCM (cùng điểm) nhưng không lấy trường điểm thấp hơn.
        var best = scores[0].Score;
        var ids = scores.Where(x => x.Score >= best - 0.05).Select(x => x.Id).Take(limit).ToList();
        return await db.Campuses.AsNoTracking().Where(c => ids.Contains(c.Id))
            .OrderBy(c => c.SchoolName).ThenBy(c => c.Name).ToListAsync(ct);
    }

    private sealed class CampusScore
    {
        public Guid Id { get; set; }

        public double Score { get; set; }
    }

    public Task<List<Campus>> GetAllForImportAsync(CancellationToken ct) => db.Campuses.ToListAsync(ct);

    public void Add(Campus campus) => db.Campuses.Add(campus);
}

public sealed class AuditLogRepository(AppDbContext db) : IAuditLogRepository
{
    public void Add(AuditLog log) => db.AuditLogs.Add(log);
}

public sealed class RefreshTokenRepository(AppDbContext db) : IRefreshTokenRepository
{
    public void Add(RefreshToken token) => db.RefreshTokens.Add(token);

    public Task<RefreshToken?> GetByHashAsync(string tokenHash, CancellationToken ct) =>
        db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == tokenHash, ct);

    public async Task<bool> TryRevokeAsync(Guid tokenId, DateTime now, Guid? replacedByTokenId, CancellationToken ct) =>
        await db.RefreshTokens.Where(t => t.Id == tokenId && t.RevokedAt == null).ExecuteUpdateAsync(s => s
            .SetProperty(t => t.RevokedAt, now)
            .SetProperty(t => t.ReplacedByTokenId, replacedByTokenId), ct) == 1;

    public Task RevokeAllAsync(Guid userId, DateTime now, CancellationToken ct) =>
        db.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);
}

public sealed class ExternalLogRepository(AppDbContext db) : IExternalLogRepository
{
    public void Add(ExternalLog log) => db.ExternalLogs.Add(log);
}

public sealed class UnitOfWork(AppDbContext db) : IUnitOfWork
{
    public Task SaveChangesAsync(CancellationToken ct) => db.SaveChangesAsync(ct);
}
