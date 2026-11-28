using RoomMate.Application.ServiceInterfaces;
using RoomMate.Infrastructure.ExternalServices;

namespace RoomMate.Presentation.BackgroundServices;

/// <summary>Đọc hàng đợi đẩy và gửi qua FCM, mỗi tin một scope; lỗi một tin không làm dừng các tin sau.</summary>
public sealed class PushDispatchJob(InMemoryPushQueue queue, IServiceScopeFactory scopeFactory, ILogger<PushDispatchJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var message in queue.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                await scope.ServiceProvider.GetRequiredService<INotificationService>().DispatchPushAsync(message, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Thông báo trong app vẫn còn (SRS mục 14: FCM lỗi thì thông báo vẫn nằm trong trung tâm thông báo).
                logger.LogWarning(ex, "Push notification {Type} to {UserId} failed", message.Type, message.UserId);
            }
        }
    }
}

/// <summary>
/// Mỗi 5 phút: nhắc lịch xem phòng trước 2 giờ (FR-APT-05), nhắc chủ trọ xác nhận còn trống sau 30 ngày (BR-15), xóa thông báo
/// quá 90 ngày (BR-38).
/// </summary>
public sealed class NotificationJob(IServiceScopeFactory scopeFactory, ILogger<NotificationJob> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Notification job failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task<(int AppointmentReminders, int ListingReminders, int Deleted)> RunOnceAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<INotificationService>().RunScheduledAsync(ct);
        if (result.AppointmentReminders + result.ListingReminders + result.Deleted > 0)
            logger.LogInformation("Notifications: {Appointments} viewing reminders, {Listings} listing reminders, {Deleted} old deleted",
                result.AppointmentReminders, result.ListingReminders, result.Deleted);
        return result;
    }
}
