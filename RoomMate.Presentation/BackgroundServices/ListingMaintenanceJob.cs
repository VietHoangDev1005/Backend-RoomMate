using RoomMate.Application.RepositoryInterfaces;

namespace RoomMate.Presentation.BackgroundServices;

/// <summary>
/// Mỗi giờ: BR-14 phòng Sắp trống đến ngày trống (giờ Việt Nam) thì chuyển Còn trống; BR-15 tin Đã duyệt đang hiển thị
/// không được cập nhật hoặc xác nhận trong 45 ngày thì chuyển Ẩn. Lần đầu chạy ngay khi API khởi động.
/// shortcut: chưa nhắc chủ trọ ở mốc 30 ngày (BR-15) vì chưa có hệ thống thông báo (FR-NOTI); thêm khi làm FR-NOTI.
/// </summary>
public sealed class ListingMaintenanceJob(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<ListingMaintenanceJob> logger) : BackgroundService
{
    public const int AutoHideAfterDays = 45;
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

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
                logger.LogError(ex, "Listing maintenance failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task<(int Promoted, int Hidden)> RunOnceAsync(CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        using var scope = scopeFactory.CreateScope();
        var listings = scope.ServiceProvider.GetRequiredService<IListingRepository>();

        var promoted = await listings.PromoteAvailableSoonAsync(DateOnly.FromDateTime(now.AddHours(7)), ct);
        var hidden = await listings.HideStaleRoomsAsync(now.AddDays(-AutoHideAfterDays), ct);
        if (promoted > 0 || hidden > 0)
            logger.LogInformation("Listing maintenance: {Promoted} rooms now available, {Hidden} stale rooms hidden", promoted, hidden);
        return (promoted, hidden);
    }
}
