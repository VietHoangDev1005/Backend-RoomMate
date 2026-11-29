namespace RoomMate.Domain.DTO;

/// <summary>Thông báo mặc định trong APIResponse.</summary>
public static class ApiMessages
{
    public const string Success = "Success";
    public const string Created = "Created successfully";
}

/// <summary>Chi tiết lỗi trong APIResponse.Error: mã lỗi cố định để FE dịch, lỗi theo từng trường, số giây phải chờ (429).</summary>
public record ApiError(string Code, IReadOnlyDictionary<string, string[]>? Errors = null, int? RetryAfterSeconds = null);

/// <summary>
/// Quy ước response cho FE: mọi API trả { statusCode, message, content, error }.
/// Thành công: content là dữ liệu, error = null. Lỗi: content = null, error = ApiError.
/// </summary>
public class APIResponse
{
    public int StatusCode { get; set; }

    public string Message { get; set; } = string.Empty;

    public object? Error { get; set; }

    public APIResponse(int statusCode, string message)
    {
        StatusCode = statusCode;
        Message = message;
    }

    public APIResponse(int statusCode, string message, object? error)
    {
        StatusCode = statusCode;
        Message = message;
        Error = error;
    }

    public static APIResponse<object> Fail(string message, int statusCode = 400) => new(statusCode, message, null);

    public static APIResponse<object> Fail(string message, int statusCode, object? error) => new(statusCode, message, null, error);

    public static APIResponse<object> Success(string message = ApiMessages.Success, int statusCode = 200) => new(statusCode, message, null);
}

/// <summary>APIResponse kèm dữ liệu kiểu T.</summary>
public class APIResponse<T> : APIResponse
{
    public T? Content { get; set; }

    public APIResponse(int statusCode, string message, T? content) : base(statusCode, message) => Content = content;

    public APIResponse(int statusCode, string message, T? content, object? error) : base(statusCode, message, error) => Content = content;

    public static new APIResponse<T> Fail(string message, int statusCode = 400) => new(statusCode, message, default);

    public static new APIResponse<T> Fail(string message, int statusCode, object? error) => new(statusCode, message, default, error);

    public static APIResponse<T> Success(T content, string message = ApiMessages.Success, int statusCode = 200) => new(statusCode, message, content);
}
