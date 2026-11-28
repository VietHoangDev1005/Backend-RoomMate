using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Infrastructure.ExternalServices;
using RoomMate.Infrastructure.Repositories;
using RoomMate.Infrastructure.Services;
using StackExchange.Redis;

namespace RoomMate.Infrastructure;

public static class DependencyInjection
{
    /// <param name="isDevelopment">Máy dev chưa cấu hình SMTP thì email được ghi ra log thay vì gửi.</param>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config, bool isDevelopment)
    {
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<ICampusRepository, CampusRepository>();
        services.AddScoped<ICatalogRepository, CatalogRepository>();
        services.AddScoped<IListingRepository, ListingRepository>();
        services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
        services.AddScoped<IExternalLogRepository, ExternalLogRepository>();
        services.AddScoped<IUnitOfWork, UnitOfWork>();

        // OTP và bộ đếm giới hạn gửi lưu trên Redis (BR-03, BR-04). abortConnect=False trong chuỗi kết nối: Redis lỗi lúc
        // khởi động thì API vẫn chạy, request cần OTP trả 503 và tự kết nối lại sau.
        var redis = config.GetConnectionString("Redis");
        if (string.IsNullOrWhiteSpace(redis)) throw new InvalidOperationException("Thiếu cấu hình ConnectionStrings:Redis (biến môi trường ConnectionStrings__Redis).");
        services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(redis));
        services.AddSingleton<IOtpStore, RedisOtpStore>();

        services.AddSingleton<IAdministrativeDivisionSource, VietnamDivisionSource>();
        services.AddSingleton<IPasswordHashService, PasswordHashService>();
        services.AddSingleton<ITokenService, TokenService>();

        var smtpConfigured = !string.IsNullOrWhiteSpace(config["SmtpSettings:Password"]);
        if (smtpConfigured) services.AddSingleton<IEmailSender, SmtpEmailSender>();
        else if (isDevelopment) services.AddSingleton<IEmailSender, LogEmailSender>();
        else throw new InvalidOperationException("Thiếu cấu hình SmtpSettings (SmtpSettings__Server, SmtpSettings__Username, SmtpSettings__Password, SmtpSettings__SenderEmail).");

        return services;
    }
}
