using FirebaseAdmin;
using Google.Apis.Auth.OAuth2;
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
        services.AddScoped<IAuditLogRepository, AuditLogRepository>();
        services.AddScoped<IRoomSearchRepository, RoomSearchRepository>();
        services.AddScoped<ITravelTimeRepository, TravelTimeRepository>();
        services.AddScoped<IAppointmentRepository, AppointmentRepository>();
        services.AddScoped<IReviewRepository, ReviewRepository>();
        services.AddScoped<INotificationRepository, NotificationRepository>();
        services.AddScoped<IChatRepository, ChatRepository>();
        services.AddScoped<IAdminRepository, AdminRepository>();
        services.AddScoped<ITenancyRepository, TenancyRepository>();
        services.AddScoped<IInvoiceRepository, InvoiceRepository>();
        services.AddScoped<IExpenseRepository, ExpenseRepository>();
        services.AddScoped<IAiRepository, AiRepository>();
        services.AddScoped<IRoommateRepository, RoommateRepository>();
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
        services.AddSingleton<ITravelTimeProvider, OpenRouteServiceClient>();
        services.AddSingleton<IGeminiClient, GeminiClient>();
        services.AddSingleton<IExternalLoginVerifier, ExternalLoginVerifier>();
        // Thông báo đẩy: hàng đợi trong bộ nhớ (PushDispatchJob đọc) và Firebase Cloud Messaging.
        services.AddSingleton<InMemoryPushQueue>();
        services.AddSingleton<IPushQueue>(sp => sp.GetRequiredService<InMemoryPushQueue>());
        services.AddSingleton<IPushSender, FirebasePushSender>();
        services.AddSingleton<IPasswordHashService, PasswordHashService>();
        services.AddSingleton<ITokenService, TokenService>();

        var smtpConfigured = !string.IsNullOrWhiteSpace(config["SmtpSettings:Password"]);
        if (smtpConfigured) services.AddSingleton<IEmailSender, SmtpEmailSender>();
        else if (isDevelopment) services.AddSingleton<IEmailSender, LogEmailSender>();
        else throw new InvalidOperationException("Thiếu cấu hình SmtpSettings (SmtpSettings__Server, SmtpSettings__Username, SmtpSettings__Password, SmtpSettings__SenderEmail).");

        InitializeFirebase(config);
        return services;
    }

    /// <summary>
    /// Khởi tạo Firebase Admin SDK một lần cho cả app (FCM, gói Spark miễn phí - FR-NOTI-02). Khóa service account là bí mật:
    /// máy dev đặt Firebase:CredentialPath trỏ tới file .json nằm ngoài repo; khi deploy đặt nội dung file vào biến môi trường
    /// Firebase__CredentialJson. Thiếu cấu hình thì bỏ qua (thông báo vẫn lưu và gửi realtime, chỉ không đẩy khi app đóng);
    /// file khóa sai thì báo lỗi ngay lúc khởi động thay vì lúc gửi thông báo đầu tiên.
    /// </summary>
    private static void InitializeFirebase(IConfiguration config)
    {
        var json = config["Firebase:CredentialJson"];
        var path = config["Firebase:CredentialPath"];
        if (string.IsNullOrWhiteSpace(json) && string.IsNullOrWhiteSpace(path))
        {
            Console.WriteLine("[WARN] Firebase chưa được cấu hình: thông báo đẩy (FCM) sẽ không được gửi.");
            return;
        }

        if (FirebaseApp.DefaultInstance is not null) return;
        var credential = !string.IsNullOrWhiteSpace(json)
            ? CredentialFactory.FromJson<ServiceAccountCredential>(json)
            : CredentialFactory.FromFile<ServiceAccountCredential>(path!);
        FirebaseApp.Create(new AppOptions { Credential = credential.ToGoogleCredential() });
    }
}
