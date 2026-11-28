using RoomMate.Application.ServiceInterfaces;

namespace RoomMate.Presentation.BackgroundServices;

/// <summary>
/// BR-22, BR-23, BR-24: mỗi 30 phút cập nhật khoảng cách đường chim bay của dãy trọ chờ tính và gọi OpenRouteService cho một lô
/// dãy trọ. ORS lỗi hoặc hết hạn mức ngày thì tạm dừng tới 0:00 hôm sau (giờ Việt Nam). Lần đầu chạy khi API khởi động.
/// </summary>
public sealed class TravelTimeJob(IServiceScopeFactory scopeFactory, ILogger<TravelTimeJob> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(30);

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
                logger.LogError(ex, "Travel time job failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task<TravelTimeRunResult> RunOnceAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<ITravelTimeService>().RunAsync(ct);
        if (result.PropertiesTimed > 0 || result.PausedUntilTomorrow)
            logger.LogInformation("Travel times: {Rows} straight-line rows, {Timed} properties timed with {Requests} ORS requests{Paused}",
                result.StraightLineRows, result.PropertiesTimed, result.Requests, result.PausedUntilTomorrow ? ", paused until tomorrow" : "");
        return result;
    }
}
