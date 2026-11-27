using Microsoft.Extensions.DependencyInjection;

namespace RoomMate.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);

        // Service nghiệp vụ (Services/) và validator (Validators/) đăng ký ở đây khi viết tới từng module.

        return services;
    }
}
