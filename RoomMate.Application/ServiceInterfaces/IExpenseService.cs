using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;

namespace RoomMate.Application.ServiceInterfaces;

/// <summary>FR-SPL-01 đến FR-SPL-07: chi tiêu chung, chia hóa đơn tiền phòng, số dư, trả nợ, nhắc nợ, lịch sử, thống kê.</summary>
public interface IExpenseService
{
    Task<PagedResponse<ExpenseResponse>> GetPageAsync(Guid userId, Guid tenancyId, string? kind, int page, CancellationToken ct);

    Task<ExpenseResponse> GetAsync(Guid userId, Guid expenseId, CancellationToken ct);

    Task<ExpenseResponse> CreateAsync(Guid userId, Guid tenancyId, ExpenseRequest request, CancellationToken ct);

    Task<ExpenseResponse> UpdateAsync(Guid userId, Guid expenseId, ExpenseRequest request, CancellationToken ct);

    /// <summary>Xóa chi tiêu (người tạo) hoặc hủy khoản trả nợ chưa được xác nhận (người trả).</summary>
    Task DeleteAsync(Guid userId, Guid expenseId, CancellationToken ct);

    Task<List<ExpenseHistoryItem>> GetHistoryAsync(Guid userId, Guid expenseId, CancellationToken ct);

    Task<ExpenseResponse> SplitInvoiceAsync(Guid userId, Guid invoiceId, SplitInvoiceRequest request, CancellationToken ct);

    Task<BalancesResponse> GetBalancesAsync(Guid userId, Guid tenancyId, CancellationToken ct);

    Task RemindDebtAsync(Guid userId, Guid tenancyId, DebtReminderRequest request, CancellationToken ct);

    Task<ExpenseResponse> CreateSettlementAsync(Guid userId, Guid tenancyId, SettlementRequest request, CancellationToken ct);

    Task<ExpenseResponse> ConfirmSettlementAsync(Guid userId, Guid settlementId, CancellationToken ct);

    Task<ExpenseResponse> RejectSettlementAsync(Guid userId, Guid settlementId, CancellationToken ct);

    Task RemindSettlementAsync(Guid userId, Guid settlementId, CancellationToken ct);

    Task<ExpenseStatsResponse> GetStatsAsync(Guid userId, Guid tenancyId, int? year, CancellationToken ct);
}
