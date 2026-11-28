using Microsoft.EntityFrameworkCore;
using Npgsql;
using StackExchange.Redis;
using RoomMate.Domain.DTO;
using RoomMate.Domain.Exceptions;

namespace RoomMate.Presentation.Middlewares;

/// <summary>
/// Đổi lỗi thành APIResponse { statusCode, message, content = null, error = { code, errors?, retryAfterSeconds? } } với
/// thông báo tiếng Anh; FE dịch theo error.code.
/// </summary>
public sealed class ExceptionMiddleware(RequestDelegate next, ILogger<ExceptionMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (AppException ex)
        {
            await WriteAsync(context, ex.StatusCode, ex.Code, ex.Message, ex.Errors, ex.RetryAfterSeconds);
        }
        catch (Exception ex) when (ex is RedisException or RedisTimeoutException)
        {
            // NFR-04: Redis (nơi lưu OTP) lỗi thì báo tạm thời không khả dụng, không làm sập API.
            logger.LogWarning(ex, "Redis unavailable for {Method} {Path}", context.Request.Method, context.Request.Path);
            await WriteAsync(context, 503, "SERVICE_UNAVAILABLE", "The service is temporarily unavailable. Please try again in a moment.");
        }
        catch (DbUpdateConcurrencyException)
        {
            // Hai request cùng sửa một bản ghi (ví dụ gửi nhiều lần xác minh OTP song song): chỉ một request được ghi.
            await WriteAsync(context, 409, "CONCURRENT_REQUEST", "Another request was processed at the same time. Please try again.");
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            await WriteAsync(context, 409, "DUPLICATE_RECORD", "This record already exists (for example the email, phone number or code is already in use).");
        }
        catch (Exception ex) when (!context.RequestAborted.IsCancellationRequested)
        {
            logger.LogError(ex, "Unhandled exception for {Method} {Path}", context.Request.Method, context.Request.Path);
            await WriteAsync(context, 500, "INTERNAL_ERROR", "An unexpected error occurred. Please try again later.");
        }
    }

    private static Task WriteAsync(HttpContext context, int status, string code, string message,
        IReadOnlyDictionary<string, string[]>? errors = null, int? retryAfterSeconds = null)
    {
        if (context.Response.HasStarted) return Task.CompletedTask;
        context.Response.Clear();
        context.Response.StatusCode = status;
        if (retryAfterSeconds is not null) context.Response.Headers.RetryAfter = retryAfterSeconds.Value.ToString();
        return context.Response.WriteAsJsonAsync(APIResponse.Fail(message, status, new ApiError(code, errors, retryAfterSeconds)));
    }
}
