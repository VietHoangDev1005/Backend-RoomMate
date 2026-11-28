using Microsoft.Extensions.Options;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Domain.Settings;

namespace RoomMate.Presentation.BackgroundServices;

/// <summary>
/// BR-09: mỗi giờ xóa hẳn tài khoản chưa xác minh (is_verified = false) đã tạo quá 12 giờ; bỏ qua tài khoản đã xác minh.
/// Chạy bằng BackgroundService có sẵn của .NET (không dùng Hangfire). Lần đầu chạy ngay khi API khởi động.
/// </summary>
public sealed class UnverifiedAccountCleanupJob(
    IServiceScopeFactory scopeFactory,
    IOptions<OtpSettings> options,
    TimeProvider timeProvider,
    ILogger<UnverifiedAccountCleanupJob> logger) : BackgroundService
{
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
                // Database tạm lỗi: ghi log và thử lại ở lượt sau, không làm dừng API.
                logger.LogError(ex, "Unverified account cleanup failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>Chạy một lượt dọn; trả về số tài khoản đã xóa.</summary>
    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        var cutoff = timeProvider.GetUtcNow().UtcDateTime.AddHours(-options.Value.UnverifiedAccountLifetimeHours);
        using var scope = scopeFactory.CreateScope();
        var deleted = await scope.ServiceProvider.GetRequiredService<IUserRepository>().DeleteUnverifiedCreatedBeforeAsync(cutoff, ct);
        if (deleted > 0) logger.LogInformation("Deleted {Count} unverified accounts created before {Cutoff:o}", deleted, cutoff);
        return deleted;
    }
}
