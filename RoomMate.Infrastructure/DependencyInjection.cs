using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace RoomMate.Infrastructure;

public static class DependencyInjection
{
    /// <param name="isDevelopment">Dùng khi cần chọn bản cài đặt riêng cho máy dev (ví dụ ghi OTP ra log thay vì gửi email).</param>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config, bool isDevelopment)
    {
        // Repository (Repositories/), service kỹ thuật (Services/) và dịch vụ bên ngoài (ExternalServices/)
        // đăng ký ở đây khi viết tới từng module.

        return services;
    }
}
