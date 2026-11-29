using Microsoft.Extensions.Options;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Domain.Settings;
using StackExchange.Redis;

namespace RoomMate.Infrastructure.Repositories;

/// <summary>
/// Lưu OTP trên Redis (BR-03, BR-04). Khóa:
///   {prefix}otp:{purpose}:{email}        hash: code, created, expires (Unix ms), attempts
///   {prefix}otp-sends:{purpose}:{email}  sorted set các lần gửi (score = Unix ms) để đếm 5 lần / 24 giờ
///   {prefix}otp-ip:{ip}                  sorted set các lần gửi theo IP
///   {prefix}otp-lock:{purpose}:{email}   thời điểm hết khóa (Unix ms)
/// Mã lưu dạng chữ thường: chỉ backend có mật khẩu Redis, và mã tự hết hạn sau 1 phút.
/// </summary>
public sealed class RedisOtpStore(IConnectionMultiplexer redis, IOptions<OtpSettings> options) : IOtpStore
{
    private readonly OtpSettings _otp = options.Value;
    private IDatabase Db => redis.GetDatabase();

    // HINCRBY chỉ khi mã còn tồn tại (không tạo hash rỗng khi mã đã bị xóa).
    private const string IncrementIfExists =
        "if redis.call('EXISTS', KEYS[1]) == 1 then return redis.call('HINCRBY', KEYS[1], 'attempts', 1) else return 0 end";

    public async Task<OtpEntry?> GetAsync(string purpose, string email)
    {
        var fields = await Db.HashGetAllAsync(OtpKey(purpose, email));
        if (fields.Length == 0) return null;
        var map = fields.ToDictionary(f => f.Name.ToString(), f => f.Value);
        return new OtpEntry(
            map["code"].ToString(),
            FromMs((long)map["created"]),
            FromMs((long)map["expires"]),
            (int)map["attempts"]);
    }

    public async Task<string> SaveAsync(string purpose, string email, string? ip, string code, DateTime createdAt, DateTime expiresAt)
    {
        var sendId = Guid.NewGuid().ToString("N");
        var createdMs = ToMs(createdAt);
        var windowStartMs = ToMs(createdAt.AddHours(-_otp.SendWindowHours));
        var window = TimeSpan.FromHours(_otp.SendWindowHours);
        var otpKey = OtpKey(purpose, email);
        var sendsKey = SendsKey(purpose, email);

        var tx = Db.CreateTransaction();
        _ = tx.KeyDeleteAsync(otpKey);
        _ = tx.HashSetAsync(otpKey,
        [
            new HashEntry("code", code),
            new HashEntry("created", createdMs),
            new HashEntry("expires", ToMs(expiresAt)),
            new HashEntry("attempts", 0),
        ]);
        // Giữ mã thêm 5 phút sau khi hết hạn để báo "mã đã hết hạn" thay vì "không có mã", rồi Redis tự xóa.
        _ = tx.KeyExpireAsync(otpKey, TimeSpan.FromSeconds(Math.Max(_otp.ValiditySeconds, _otp.ResendCooldownSeconds)) + TimeSpan.FromMinutes(5));
        _ = tx.SortedSetRemoveRangeByScoreAsync(sendsKey, double.NegativeInfinity, windowStartMs);
        _ = tx.SortedSetAddAsync(sendsKey, sendId, createdMs);
        _ = tx.KeyExpireAsync(sendsKey, window);
        if (ip is not null)
        {
            var ipKey = IpKey(ip);
            _ = tx.SortedSetRemoveRangeByScoreAsync(ipKey, double.NegativeInfinity, windowStartMs);
            _ = tx.SortedSetAddAsync(ipKey, sendId, createdMs);
            _ = tx.KeyExpireAsync(ipKey, window);
        }

        if (!await tx.ExecuteAsync()) throw new RedisException("Could not save the OTP to Redis.");
        return sendId;
    }

    public async Task UndoSendAsync(string purpose, string email, string? ip, string sendId)
    {
        var tx = Db.CreateTransaction();
        _ = tx.KeyDeleteAsync(OtpKey(purpose, email));
        _ = tx.SortedSetRemoveAsync(SendsKey(purpose, email), sendId);
        if (ip is not null) _ = tx.SortedSetRemoveAsync(IpKey(ip), sendId);
        await tx.ExecuteAsync();
    }

    public async Task<int> CountSendsAsync(string purpose, string email, DateTime since) =>
        (int)await Db.SortedSetLengthAsync(SendsKey(purpose, email), ToMs(since), double.PositiveInfinity, Exclude.Start);

    public async Task<int> CountIpSendsAsync(string ip, DateTime since) =>
        (int)await Db.SortedSetLengthAsync(IpKey(ip), ToMs(since), double.PositiveInfinity, Exclude.Start);

    public async Task<int> IncrementAttemptsAsync(string purpose, string email) =>
        (int)await Db.ScriptEvaluateAsync(IncrementIfExists, [OtpKey(purpose, email)]);

    public Task<bool> ConsumeAsync(string purpose, string email) => Db.KeyDeleteAsync(OtpKey(purpose, email));

    public async Task<DateTime?> GetLockedUntilAsync(string purpose, string email)
    {
        var value = await Db.StringGetAsync(LockKey(purpose, email));
        return value.HasValue ? FromMs((long)value) : null;
    }

    public async Task LockAsync(string purpose, string email, DateTime lockedUntil)
    {
        var tx = Db.CreateTransaction();
        _ = tx.StringSetAsync(LockKey(purpose, email), ToMs(lockedUntil), TimeSpan.FromHours(_otp.LockHours));
        _ = tx.KeyDeleteAsync(OtpKey(purpose, email));
        if (!await tx.ExecuteAsync()) throw new RedisException("Could not lock the email in Redis.");
    }

    private RedisKey OtpKey(string purpose, string email) => $"{_otp.RedisKeyPrefix}otp:{purpose}:{email}";

    private RedisKey SendsKey(string purpose, string email) => $"{_otp.RedisKeyPrefix}otp-sends:{purpose}:{email}";

    private RedisKey IpKey(string ip) => $"{_otp.RedisKeyPrefix}otp-ip:{ip}";

    private RedisKey LockKey(string purpose, string email) => $"{_otp.RedisKeyPrefix}otp-lock:{purpose}:{email}";

    private static long ToMs(DateTime utc) => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeMilliseconds();

    private static DateTime FromMs(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime;
}
