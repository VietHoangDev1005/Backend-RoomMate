using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using RoomMate.Domain.DTO;

namespace RoomMate.Presentation.Filters;

/// <summary>
/// Bọc mọi kết quả thành công của controller vào APIResponse { statusCode, message, content, error = null } để controller chỉ
/// trả dữ liệu. 204 No Content đổi thành 200 kèm APIResponse không có content, để FE luôn nhận cùng một dạng.
/// Lỗi do ExceptionMiddleware, ApiBehavior (model không hợp lệ) và JwtBearer (401/403) trả cùng định dạng.
/// </summary>
public sealed class ApiResponseFilter : IAsyncResultFilter
{
    public Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        switch (context.Result)
        {
            case ObjectResult { Value: not APIResponse } result when (result.StatusCode ?? StatusCodes.Status200OK) is >= 200 and < 300:
                var status = result.StatusCode ?? StatusCodes.Status200OK;
                context.Result = new ObjectResult(new APIResponse<object>(status, MessageFor(status), result.Value)) { StatusCode = status };
                break;
            case StatusCodeResult { StatusCode: StatusCodes.Status204NoContent }:
                context.Result = new ObjectResult(APIResponse.Success()) { StatusCode = StatusCodes.Status200OK };
                break;
        }

        return next();
    }

    private static string MessageFor(int status) => status == StatusCodes.Status201Created ? ApiMessages.Created : ApiMessages.Success;
}
