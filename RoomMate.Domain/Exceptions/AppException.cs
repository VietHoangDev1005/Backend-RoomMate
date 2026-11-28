namespace RoomMate.Domain.Exceptions;

/// <summary>
/// Lỗi nghiệp vụ trả thẳng về client: mã HTTP, mã lỗi cố định để client xử lý, thông báo tiếng Anh.
/// Middleware ở Presentation đổi lớp này thành JSON { code, message, errors?, retryAfterSeconds? }.
/// </summary>
public class AppException(int statusCode, string code, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;

    public string Code { get; } = code;

    /// <summary>Lỗi theo từng trường dữ liệu (400 Validation).</summary>
    public IReadOnlyDictionary<string, string[]>? Errors { get; init; }

    /// <summary>Số giây phải chờ trước khi thử lại (429); cũng được gửi trong header Retry-After.</summary>
    public int? RetryAfterSeconds { get; init; }
}
