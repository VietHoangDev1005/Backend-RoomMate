using RoomMate.Application.ServiceInterfaces;

namespace RoomMate.Presentation.BackgroundServices;

/// <summary>
/// Mỗi giờ (lần đầu ngay khi API khởi động): lời mời ở ghép quá 7 ngày chuyển Hết hạn (BR-44); hồ sơ 57 ngày chưa cập nhật thì
/// nhắc, 60 ngày thì tự tắt (BR-41); báo hồ sơ mới hợp từ 80 điểm, mỗi người tối đa một lần mỗi ngày (FR-RM-08).
/// Logic nằm ở IRoommateService.RunScheduledAsync để test gọi thẳng.
/// </summary>
public sealed class RoommateJob(IServiceScopeFactory scopeFactory, JobMonitor monitor, ILogger<RoommateJob> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            await monitor.RunAsync(nameof(RoommateJob), () => RunOnceAsync(stoppingToken), stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task<RoommateJobResult> RunOnceAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<IRoommateService>().RunScheduledAsync(ct);
        if (result.ExpiredInvitations + result.ExpiryReminders + result.Deactivated + result.MatchNotifications > 0)
            logger.LogInformation("Roommates: {Expired} invitations expired, {Reminders} reminders, {Deactivated} profiles turned off, {Matches} match notifications",
                result.ExpiredInvitations, result.ExpiryReminders, result.Deactivated, result.MatchNotifications);
        return result;
    }
}
