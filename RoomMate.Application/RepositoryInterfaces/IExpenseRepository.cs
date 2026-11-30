using RoomMate.Domain.Entities;

namespace RoomMate.Application.RepositoryInterfaces;

/// <summary>Chi tiêu chung, chia hóa đơn, trả nợ (FR-SPL, BR-60 đến BR-67). Dòng đã xóa (deleted_at) bị query filter lọc.</summary>
public interface IExpenseRepository
{
    /// <summary>Kèm các phần chia, người trả, người tạo; có theo dõi thay đổi.</summary>
    Task<SharedExpense?> GetAsync(Guid id, CancellationToken ct);

    /// <summary>Mới nhất trước (theo ngày chi rồi thời điểm tạo); kind null là cả chi tiêu và trả nợ.</summary>
    Task<(List<SharedExpense> Items, int Total)> GetPageAsync(Guid tenancyId, string? kind, int page, int pageSize, CancellationToken ct);

    /// <summary>BR-64: số dư từng thành viên = tổng đã trả - tổng phần phải chịu, chỉ tính dòng Confirmed chưa xóa.</summary>
    Task<Dictionary<Guid, long>> GetBalancesAsync(Guid tenancyId, CancellationToken ct);

    Task<List<SharedExpense>> GetPendingSettlementsAsync(Guid tenancyId, CancellationToken ct);

    Task<bool> InvoiceIsSplitAsync(Guid invoiceId, CancellationToken ct);

    /// <summary>Chi tiêu gắn hóa đơn (chưa xóa), có theo dõi thay đổi.</summary>
    Task<List<SharedExpense>> GetForInvoiceAsync(Guid invoiceId, CancellationToken ct);

    /// <summary>Chi tiêu (Kind = Expense) trong năm kèm phần chia, để thống kê.</summary>
    Task<List<SharedExpense>> GetExpensesOfYearAsync(Guid tenancyId, int year, CancellationToken ct);

    Task<List<AuditLog>> GetHistoryAsync(Guid expenseId, CancellationToken ct);

    void Add(SharedExpense expense);

    void AddShare(ExpenseShare share);

    void RemoveShare(ExpenseShare share);
}
