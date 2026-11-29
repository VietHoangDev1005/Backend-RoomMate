using System.Collections.Concurrent;
using RoomMate.Domain.DTO.ResponseModel;

namespace RoomMate.Presentation.BackgroundServices;

/// <summary>
/// FR-ADM-09: chạy một lượt của job nền, ghi lần chạy gần nhất và kết quả để Admin xem. Lỗi một lượt được ghi log và
/// không làm dừng job; lượt sau chạy lại theo lịch.
/// shortcut: lưu trong bộ nhớ nên khởi động lại API thì mất lịch sử (mọi job chạy ngay khi khởi động nên có số liệu lại
/// ngay); chuyển sang Redis nếu chạy nhiều instance.
/// </summary>
public sealed class JobMonitor(TimeProvider timeProvider, ILogger<JobMonitor> logger)
{
    private sealed class State
    {
        public DateTime? StartedAt, FinishedAt, SucceededAt;
        public bool? Succeeded;
        public string? Result, Error;
        public int Runs, Failures;
    }

    private readonly ConcurrentDictionary<string, State> _jobs = new();

    public async Task RunAsync<T>(string job, Func<Task<T>> run, CancellationToken ct)
    {
        var state = _jobs.GetOrAdd(job, _ => new State());
        lock (state) state.StartedAt = Now();
        try
        {
            var result = await run();
            lock (state)
            {
                state.FinishedAt = state.SucceededAt = Now();
                state.Succeeded = true;
                state.Result = result?.ToString();
                state.Error = null;
                state.Runs++;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Background job {Job} failed", job);
            lock (state)
            {
                state.FinishedAt = Now();
                state.Succeeded = false;
                state.Error = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;
                state.Runs++;
                state.Failures++;
            }
        }
    }

    public List<JobStatusResponse> Snapshot() => _jobs.OrderBy(j => j.Key).Select(j =>
    {
        lock (j.Value)
        {
            var s = j.Value;
            return new JobStatusResponse(j.Key, s.StartedAt, s.FinishedAt, s.Succeeded, s.Result, s.Error, s.SucceededAt, s.Runs, s.Failures);
        }
    }).ToList();

    private DateTime Now() => timeProvider.GetUtcNow().UtcDateTime;
}
