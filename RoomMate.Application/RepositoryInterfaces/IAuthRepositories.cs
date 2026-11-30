using RoomMate.Domain.Entities;

namespace RoomMate.Application.RepositoryInterfaces;

public interface IUserRepository
{
    /// <summary>Tài khoản chưa xóa có email này (so sánh không phân biệt hoa thường).</summary>
    Task<User?> GetByEmailAsync(string email, CancellationToken ct);

    /// <summary>Tài khoản chưa xóa có số điện thoại E.164 này.</summary>
    Task<User?> GetByPhoneAsync(string phone, CancellationToken ct);

    /// <summary>Tài khoản đã gắn mã người dùng Google/Facebook này (FR-AUTH-10).</summary>
    Task<User?> GetByExternalIdAsync(string provider, string providerUserId, CancellationToken ct);

    Task<User?> GetByIdAsync(Guid id, CancellationToken ct);

    /// <summary>
    /// BR-05: giữ chỗ một lần thử đăng nhập trước khi kiểm tra mật khẩu (nguyên tử trong database), để nhiều request song song
    /// không thử được quá <paramref name="maxAttempts"/> mật khẩu. Trả về số lần thử liên tiếp hiện tại, null nếu đang bị khóa.
    /// </summary>
    Task<int?> TryReserveLoginAttemptAsync(Guid userId, DateTime now, int maxAttempts, CancellationToken ct);

    /// <summary>Khóa đăng nhập tới <paramref name="until"/> và đặt lại bộ đếm lần sai.</summary>
    Task LockLoginAsync(Guid userId, DateTime until, CancellationToken ct);

    /// <summary>Đăng nhập thành công: đặt lại bộ đếm lần sai, bỏ khóa, ghi thời điểm đăng nhập.</summary>
    Task ResetLoginAttemptsAsync(Guid userId, DateTime now, CancellationToken ct);

    /// <summary>Số điện thoại đang thuộc một tài khoản chưa xóa khác.</summary>
    Task<bool> IsPhoneTakenAsync(string phone, Guid? exceptUserId, CancellationToken ct);

    /// <summary>Có tài khoản bị xóa sau mốc <paramref name="since"/> dùng email hoặc số điện thoại này (BR-08).</summary>
    Task<bool> IsRecentlyDeletedAsync(string email, string? phone, DateTime since, CancellationToken ct);

    void Add(User user);

    void Remove(User user);

    /// <summary>BR-08: đang là thành viên đang ở của một lượt thuê hoạt động, hoặc là chủ trọ của lượt thuê đang hoạt động.</summary>
    Task<bool> HasActiveTenancyAsync(Guid userId, CancellationToken ct);

    /// <summary>BR-08, BR-64: còn lượt thuê nào mà số dư chia tiền của người dùng khác 0.</summary>
    Task<bool> HasOutstandingBalanceAsync(Guid userId, CancellationToken ct);

    /// <summary>Tắt hồ sơ ở ghép (khi xóa tài khoản).</summary>
    Task DeactivateRoommateProfileAsync(Guid userId, DateTime now, CancellationToken ct);

    /// <summary>BR-09: xóa hẳn tài khoản chưa xác minh tạo trước <paramref name="createdBefore"/>; trả về số tài khoản đã xóa.</summary>
    Task<int> DeleteUnverifiedCreatedBeforeAsync(DateTime createdBefore, CancellationToken ct);
}

public interface ICampusRepository
{
    /// <summary>Cơ sở trường chưa bị ẩn (BR-83: mục bị ẩn không xuất hiện trong lựa chọn mới).</summary>
    Task<Campus?> GetVisibleAsync(Guid id, CancellationToken ct);

    Task<Campus?> GetAsync(Guid id, CancellationToken ct);

    /// <summary>Có kèm Ward (tracked, để sửa).</summary>
    Task<Campus?> GetWithWardAsync(Guid id, CancellationToken ct);

    /// <summary>
    /// Tìm theo tên trường, tên viết tắt hoặc tên cơ sở, gõ không dấu vẫn ra (f_unaccent). Có kèm Ward.
    /// </summary>
    Task<List<Campus>> SearchAsync(string? query, bool includeHidden, CancellationToken ct);

    /// <summary>
    /// FR-AI-01: cơ sở trường chưa ẩn có tên trường hoặc tên viết tắt gần giống <paramref name="schoolName"/> (pg_trgm, không dấu),
    /// khớp nhất trước.
    /// </summary>
    Task<List<Campus>> MatchSchoolAsync(string schoolName, int limit, CancellationToken ct);

    /// <summary>Mọi cơ sở trường (tracked), để import CSV khớp theo tên trường + tên cơ sở.</summary>
    Task<List<Campus>> GetAllForImportAsync(CancellationToken ct);

    void Add(Campus campus);
}

/// <summary>BR-81: nhật ký thao tác Admin, chỉ thêm.</summary>
public interface IAuditLogRepository
{
    void Add(AuditLog log);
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

    Task<RefreshToken?> GetByHashAsync(string tokenHash, CancellationToken ct);

    /// <summary>Thu hồi một token nếu nó chưa bị thu hồi (nguyên tử); false nếu request khác đã dùng hoặc thu hồi trước.</summary>
    Task<bool> TryRevokeAsync(Guid tokenId, DateTime now, Guid? replacedByTokenId, CancellationToken ct);

    /// <summary>Thu hồi mọi refresh token còn hiệu lực của người dùng (đổi/đặt lại mật khẩu, đăng xuất tất cả - BR-06).</summary>
    Task RevokeAllAsync(Guid userId, DateTime now, CancellationToken ct);
}

public interface IExternalLogRepository
{
    void Add(ExternalLog log);
}

public interface IUnitOfWork
{
    Task SaveChangesAsync(CancellationToken ct);
}
