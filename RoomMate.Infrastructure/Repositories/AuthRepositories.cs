using Microsoft.EntityFrameworkCore;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Domain.Entities;
using RoomMate.Infrastructure.DBContext;

namespace RoomMate.Infrastructure.Repositories;

public sealed class UserRepository(AppDbContext db) : IUserRepository
{
    // Cột email kiểu citext nên so sánh bằng "=" đã không phân biệt hoa thường.
    public Task<User?> GetByEmailAsync(string email, CancellationToken ct) =>
        db.Users.FirstOrDefaultAsync(u => u.Email == email, ct);

    public Task<bool> IsPhoneTakenAsync(string phone, Guid? exceptUserId, CancellationToken ct) =>
        db.Users.AnyAsync(u => u.Phone == phone && u.Id != exceptUserId, ct);

    public Task<bool> IsRecentlyDeletedAsync(string email, string? phone, DateTime since, CancellationToken ct) =>
        db.Users.IgnoreQueryFilters()
            .AnyAsync(u => u.DeletedAt != null && u.DeletedAt > since && (u.Email == email || (phone != null && u.Phone == phone)), ct);

    public void Add(User user) => db.Users.Add(user);

    public void Remove(User user) => db.Users.Remove(user);
}

public sealed class RefreshTokenRepository(AppDbContext db) : IRefreshTokenRepository
{
    public void Add(RefreshToken token) => db.RefreshTokens.Add(token);
}

public sealed class ExternalLogRepository(AppDbContext db) : IExternalLogRepository
{
    public void Add(ExternalLog log) => db.ExternalLogs.Add(log);
}

public sealed class UnitOfWork(AppDbContext db) : IUnitOfWork
{
    public Task SaveChangesAsync(CancellationToken ct) => db.SaveChangesAsync(ct);
}
