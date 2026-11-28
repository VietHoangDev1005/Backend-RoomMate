using RoomMate.Application.RepositoryInterfaces;

namespace RoomMate.Tests.Infrastructure;

/// <summary>
/// Thay RedisOtpStore khi chạy test trên máy, để không tốn lượt lệnh của Redis Upstash (gói miễn phí 500k lệnh/tháng).
/// Cùng hành vi với RedisOtpStore: chỉ mã mới nhất có hiệu lực, đếm lượt gửi theo email và IP, tăng lượt nhập nguyên tử.
/// CI vẫn chạy với Redis thật (container trên máy CI, đặt ROOMMATE_TEST_REDIS=1) để kiểm tra RedisOtpStore.
/// </summary>
public sealed class InMemoryOtpStore : IOtpStore
{
    private sealed record Send(string Id, DateTime At);

    private readonly object _gate = new();
    private readonly Dictionary<string, OtpEntry> _codes = [];
    private readonly Dictionary<string, List<Send>> _sends = [];
    private readonly Dictionary<string, List<Send>> _ipSends = [];
    private readonly Dictionary<string, DateTime> _locks = [];

    public Task<OtpEntry?> GetAsync(string purpose, string email)
    {
        lock (_gate) return Task.FromResult(_codes.GetValueOrDefault(Key(purpose, email)));
    }

    public Task<string> SaveAsync(string purpose, string email, string? ip, string code, DateTime createdAt, DateTime expiresAt)
    {
        var id = Guid.NewGuid().ToString("N");
        lock (_gate)
        {
            _codes[Key(purpose, email)] = new OtpEntry(code, createdAt, expiresAt, 0);
            List(_sends, Key(purpose, email)).Add(new Send(id, createdAt));
            if (ip is not null) List(_ipSends, ip).Add(new Send(id, createdAt));
        }
        return Task.FromResult(id);
    }

    public Task UndoSendAsync(string purpose, string email, string? ip, string sendId)
    {
        lock (_gate)
        {
            _codes.Remove(Key(purpose, email));
            List(_sends, Key(purpose, email)).RemoveAll(s => s.Id == sendId);
            if (ip is not null) List(_ipSends, ip).RemoveAll(s => s.Id == sendId);
        }
        return Task.CompletedTask;
    }

    public Task<int> CountSendsAsync(string purpose, string email, DateTime since)
    {
        lock (_gate) return Task.FromResult(List(_sends, Key(purpose, email)).Count(s => s.At > since));
    }

    public Task<int> CountIpSendsAsync(string ip, DateTime since)
    {
        lock (_gate) return Task.FromResult(List(_ipSends, ip).Count(s => s.At > since));
    }

    public Task<int> IncrementAttemptsAsync(string purpose, string email)
    {
        lock (_gate)
        {
            if (!_codes.TryGetValue(Key(purpose, email), out var entry)) return Task.FromResult(0);
            _codes[Key(purpose, email)] = entry with { FailedAttempts = entry.FailedAttempts + 1 };
            return Task.FromResult(entry.FailedAttempts + 1);
        }
    }

    public Task<bool> ConsumeAsync(string purpose, string email)
    {
        lock (_gate) return Task.FromResult(_codes.Remove(Key(purpose, email)));
    }

    public Task<DateTime?> GetLockedUntilAsync(string purpose, string email)
    {
        lock (_gate) return Task.FromResult(_locks.TryGetValue(Key(purpose, email), out var until) ? until : (DateTime?)null);
    }

    public Task LockAsync(string purpose, string email, DateTime lockedUntil)
    {
        lock (_gate)
        {
            _locks[Key(purpose, email)] = lockedUntil;
            _codes.Remove(Key(purpose, email));
        }
        return Task.CompletedTask;
    }

    private static string Key(string purpose, string email) => purpose + ":" + email;

    private static List<Send> List(Dictionary<string, List<Send>> map, string key) =>
        map.TryGetValue(key, out var list) ? list : map[key] = [];
}
