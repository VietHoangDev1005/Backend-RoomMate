using Microsoft.Extensions.Options;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.Settings;

namespace RoomMate.Presentation.BackgroundServices;

/// <summary>
/// Đồng bộ danh mục tỉnh/thành, xã/phường khi API khởi động và mỗi WardSync:IntervalHours giờ (mặc định 24), để khi Nhà nước
/// sáp nhập thì app và web tự có danh mục mới. Nguồn lỗi hoặc dữ liệu không qua kiểm tra thì giữ nguyên danh mục cũ và thử lại lượt sau.
/// </summary>
public sealed class WardSyncJob(
    IServiceScopeFactory scopeFactory,
    IOptions<WardSyncSettings> options,
    ILogger<WardSyncJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled) return;
        using var timer = new PeriodicTimer(TimeSpan.FromHours(Math.Max(1, options.Value.IntervalHours)));
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Ward sync failed; the current ward list is kept");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task<WardSyncResult> RunOnceAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<IWardSyncService>().SyncAsync(ct);
        logger.LogInformation(
            "Ward sync: {Provinces} provinces, {Active} active wards; added {Added}, updated {Updated}, reactivated {Reactivated}, retired {Retired} ({Unresolved} without successor)",
            result.Provinces, result.ActiveWards, result.Added, result.Updated, result.Reactivated, result.Retired, result.RetiredWithoutSuccessor);
        foreach (var warning in result.Warnings) logger.LogWarning("Ward sync: {Change}", warning);
        return result;
    }
}
