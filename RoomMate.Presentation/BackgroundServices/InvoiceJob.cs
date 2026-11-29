using RoomMate.Application.ServiceInterfaces;

namespace RoomMate.Presentation.BackgroundServices;

/// <summary>
/// Mỗi giờ: tự lập hóa đơn nháp khi tới ngày chốt và đã có chỉ số được xác nhận (FR-INV-02), chuyển hóa đơn quá hạn sang Quá hạn
/// (BR-53), nhắc thanh toán trước hạn 1 ngày, đúng ngày hạn và mỗi 3 ngày khi quá hạn (FR-INV-07; mỗi hóa đơn nhắc tối đa một lần mỗi ngày).
/// </summary>
public sealed class InvoiceJob(IServiceScopeFactory scopeFactory, JobMonitor monitor, ILogger<InvoiceJob> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            await monitor.RunAsync(nameof(InvoiceJob), () => RunOnceAsync(stoppingToken), stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task<(int Drafts, int Overdue, int Reminders)> RunOnceAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<IInvoiceService>().RunScheduledAsync(ct);
        if (result.Drafts + result.Overdue + result.Reminders > 0)
            logger.LogInformation("Invoices: {Drafts} drafts created, {Overdue} overdue, {Reminders} reminders", result.Drafts, result.Overdue, result.Reminders);
        return result;
    }
}
