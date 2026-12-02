using Microsoft.EntityFrameworkCore;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Domain.Entities;
using RoomMate.Domain.Enums;
using RoomMate.Infrastructure.DBContext;

namespace RoomMate.Infrastructure.Repositories;

public sealed class AiRepository(AppDbContext db) : IAiRepository
{
    private IQueryable<ExternalLog> Counted(string feature, DateTime since) =>
        db.ExternalLogs.Where(l => l.Provider == ExternalProvider.Gemini && l.Feature == feature && l.CountedTowardQuota && l.CreatedAt >= since);

    public Task<int> CountByUserAsync(string feature, Guid userId, DateTime since, CancellationToken ct) =>
        Counted(feature, since).CountAsync(l => l.UserId == userId, ct);

    public Task<int> CountByDeviceAsync(string feature, string deviceId, DateTime since, CancellationToken ct) =>
        Counted(feature, since).CountAsync(l => l.DeviceId == deviceId, ct);

    public Task<int> CountByIpAsync(string feature, string ipAddress, DateTime since, CancellationToken ct) =>
        Counted(feature, since).CountAsync(l => l.IpAddress == ipAddress, ct);

    public Task<int> CountGeminiRequestsAsync(DateTime since, CancellationToken ct) =>
        db.ExternalLogs.CountAsync(l => l.Provider == ExternalProvider.Gemini && l.CreatedAt >= since && (l.CountedTowardQuota || !l.Success), ct);

    public Task<string?> FindCachedSearchAsync(string queryHash, DateTime since, CancellationToken ct) =>
        db.ExternalLogs.AsNoTracking()
            .Where(l => l.QueryHash == queryHash && l.Success && l.CountedTowardQuota && l.CreatedAt >= since && l.Result != null)
            .OrderByDescending(l => l.CreatedAt)
            .Select(l => l.Result)
            .FirstOrDefaultAsync(ct);

    public void AddLog(ExternalLog log) => db.ExternalLogs.Add(log);
}
