using RoomMate.Domain.Entities;

namespace RoomMate.Application.RepositoryInterfaces;

public interface IUserRepository
{
    /// <summary>Tài khoản chưa xóa có email này (so sánh không phân biệt hoa thường).</summary>
    Task<User?> GetByEmailAsync(string email, CancellationToken ct);

    /// <summary>Số điện thoại đang thuộc một tài khoản chưa xóa khác.</summary>
    Task<bool> IsPhoneTakenAsync(string phone, Guid? exceptUserId, CancellationToken ct);

    /// <summary>Có tài khoản bị xóa sau mốc <paramref name="since"/> dùng email hoặc số điện thoại này (BR-08).</summary>
    Task<bool> IsRecentlyDeletedAsync(string email, string? phone, DateTime since, CancellationToken ct);

    void Add(User user);

    void Remove(User user);
}

/// <summary>Một mã OTP đang chờ xác minh.</summary>
public record OtpEntry(string Code, DateTime CreatedAt, DateTime ExpiresAt, int FailedAttempts);

/// <summary>
/// Nơi lưu OTP, số lần gửi theo email và IP, mốc khóa email (Redis). Mọi thời điểm truyền vào lấy từ TimeProvider của
/// ứng dụng; thời hạn tự xóa (TTL) của Redis chỉ để dọn dữ liệu, không dùng để quyết định hết hạn.
/// </summary>
public interface IOtpStore
{
    /// <summary>Mã mới nhất của email (chỉ mã mới nhất có hiệu lực - BR-03).</summary>
    Task<OtpEntry?> GetAsync(string purpose, string email);

    /// <summary>Lưu mã mới thay mã cũ và ghi một lần gửi cho email và IP; trả về id lần gửi để hoàn tác khi gửi email lỗi.</summary>
    Task<string> SaveAsync(string purpose, string email, string? ip, string code, DateTime createdAt, DateTime expiresAt);

    /// <summary>Gửi email lỗi: xóa mã vừa lưu và bỏ lần gửi đó khỏi bộ đếm.</summary>
    Task UndoSendAsync(string purpose, string email, string? ip, string sendId);

    Task<int> CountSendsAsync(string purpose, string email, DateTime since);

    Task<int> CountIpSendsAsync(string ip, DateTime since);

    /// <summary>Tăng số lần nhập (nguyên tử) trước khi so mã, để request song song không dò thêm được mã; trả 0 nếu không còn mã.</summary>
    Task<int> IncrementAttemptsAsync(string purpose, string email);

    /// <summary>Xóa mã sau khi dùng; false nếu mã đã bị dùng hoặc xóa trước đó.</summary>
    Task<bool> ConsumeAsync(string purpose, string email);

    Task<DateTime?> GetLockedUntilAsync(string purpose, string email);

    /// <summary>Khóa email tới <paramref name="lockedUntil"/> và xóa mã đang chờ.</summary>
    Task LockAsync(string purpose, string email, DateTime lockedUntil);
}

public interface IRefreshTokenRepository
{
    void Add(RefreshToken token);
}

public interface IExternalLogRepository
{
    void Add(ExternalLog log);
}

public interface IUnitOfWork
{
    Task SaveChangesAsync(CancellationToken ct);
}
