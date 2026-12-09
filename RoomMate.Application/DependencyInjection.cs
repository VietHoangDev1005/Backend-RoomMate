using Microsoft.Extensions.DependencyInjection;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Application.Services;

namespace RoomMate.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<ICatalogService, CatalogService>();
        services.AddScoped<IListingService, ListingService>();
        services.AddScoped<IWardSyncService, WardSyncService>();
        services.AddScoped<IAdminReviewService, AdminReviewService>();
        services.AddScoped<IAdminCatalogService, AdminCatalogService>();
        services.AddScoped<IAdminDashboardService, AdminDashboardService>();
        services.AddScoped<IAdminUserService, AdminUserService>();
        services.AddScoped<IAdminReportService, AdminReportService>();
        services.AddScoped<IRoomSearchService, RoomSearchService>();
        services.AddScoped<ITravelTimeService, TravelTimeService>();
        services.AddScoped<IAppointmentService, AppointmentService>();
        services.AddScoped<IReviewService, ReviewService>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<IChatService, ChatService>();
        services.AddScoped<ITenancyService, TenancyService>();
        services.AddScoped<IInvoiceService, InvoiceService>();
        services.AddScoped<IExpenseService, ExpenseService>();
        services.AddScoped<IAiService, AiService>();
        services.AddScoped<IRoommateService, RoommateService>();
        services.AddScoped<IUploadService, UploadService>();
        return services;
    }
}
