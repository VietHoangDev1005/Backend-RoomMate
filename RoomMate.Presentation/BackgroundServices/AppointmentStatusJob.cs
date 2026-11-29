using RoomMate.Application.ServiceInterfaces;

namespace RoomMate.Presentation.BackgroundServices;

/// <summary>
/// BR-33: mỗi 5 phút chuyển lịch Chờ xác nhận đã đến giờ hẹn sang Hết hạn, lịch Đã xác nhận quá giờ hẹn 2 giờ sang Đã diễn ra.
/// Chạy dày vì trạng thái lịch cần đúng giờ; xác nhận và hủy cũng tự kiểm tra giờ nên không phụ thuộc job.
/// </summary>
public sealed class AppointmentStatusJob(IServiceScopeFactory scopeFactory, ILogger<AppointmentStatusJob> logger) : BackgroundService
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
                logger.LogError(ex, "Appointment status job failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task<(int Expired, int Completed)> RunOnceAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<IAppointmentService>().UpdateStatusesAsync(ct);
        if (result.Expired > 0 || result.Completed > 0)
            logger.LogInformation("Appointments: {Expired} expired, {Completed} completed", result.Expired, result.Completed);
        return result;
    }
}
