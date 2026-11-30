using Microsoft.EntityFrameworkCore;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Domain.Entities;
using RoomMate.Domain.Enums;
using RoomMate.Infrastructure.DBContext;

namespace RoomMate.Infrastructure.Repositories;

public sealed class ExpenseRepository(AppDbContext db) : IExpenseRepository
{
    // Người tạo đã xóa tài khoản (users bị lọc xóa mềm): bỏ lọc để chi tiêu vẫn hiện (BR-08), tự lọc chi tiêu đã xóa.
    private IQueryable<SharedExpense> WithDetails() => db.SharedExpenses.IgnoreQueryFilters().Where(e => e.DeletedAt == null)
        .Include(e => e.ExpenseShares).ThenInclude(s => s.Member).ThenInclude(m => m.User)
        .Include(e => e.PaidByMember).ThenInclude(m => m.User)
        .Include(e => e.CreatedBy)
        .AsSplitQuery();

    public Task<SharedExpense?> GetAsync(Guid id, CancellationToken ct) => WithDetails().FirstOrDefaultAsync(e => e.Id == id, ct);

    public async Task<(List<SharedExpense> Items, int Total)> GetPageAsync(Guid tenancyId, string? kind, int page, int pageSize, CancellationToken ct)
    {
        var query = db.SharedExpenses.Where(e => e.TenancyId == tenancyId && (kind == null || e.Kind == kind));
        var total = await query.CountAsync(ct);
        var ids = await query.OrderByDescending(e => e.ExpenseDate).ThenByDescending(e => e.CreatedAt).ThenByDescending(e => e.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).Select(e => e.Id).ToListAsync(ct);
        var items = await WithDetails().AsNoTracking().Where(e => ids.Contains(e.Id)).ToListAsync(ct);
        return (ids.Select(id => items.First(e => e.Id == id)).ToList(), total);
    }

    public async Task<Dictionary<Guid, long>> GetBalancesAsync(Guid tenancyId, CancellationToken ct)
    {
        var confirmed = db.SharedExpenses.Where(e => e.TenancyId == tenancyId && e.Status == ExpenseStatus.Confirmed);
        var paid = await confirmed.GroupBy(e => e.PaidByMemberId).Select(g => new { g.Key, Sum = g.Sum(e => e.Amount) }).ToListAsync(ct);
        var owed = await confirmed.SelectMany(e => e.ExpenseShares).GroupBy(s => s.MemberId)
            .Select(g => new { g.Key, Sum = g.Sum(s => s.Amount) }).ToListAsync(ct);
        var balances = paid.ToDictionary(p => p.Key, p => p.Sum);
        foreach (var o in owed) balances[o.Key] = balances.GetValueOrDefault(o.Key) - o.Sum;
        return balances;
    }

    public Task<List<SharedExpense>> GetPendingSettlementsAsync(Guid tenancyId, CancellationToken ct) =>
        WithDetails().AsNoTracking()
            .Where(e => e.TenancyId == tenancyId && e.Kind == ExpenseKind.Settlement && e.Status == ExpenseStatus.Pending)
            .OrderBy(e => e.CreatedAt).ToListAsync(ct);

    public Task<bool> InvoiceIsSplitAsync(Guid invoiceId, CancellationToken ct) => db.SharedExpenses.AnyAsync(e => e.InvoiceId == invoiceId, ct);

    public Task<List<SharedExpense>> GetForInvoiceAsync(Guid invoiceId, CancellationToken ct) =>
        db.SharedExpenses.Where(e => e.InvoiceId == invoiceId).ToListAsync(ct);

    public Task<List<SharedExpense>> GetExpensesOfYearAsync(Guid tenancyId, int year, CancellationToken ct) =>
        db.SharedExpenses.AsNoTracking().Include(e => e.ExpenseShares)
            .Where(e => e.TenancyId == tenancyId && e.Kind == ExpenseKind.Expense && e.ExpenseDate.Year == year).ToListAsync(ct);

    public Task<List<AuditLog>> GetHistoryAsync(Guid expenseId, CancellationToken ct)
    {
        var id = expenseId.ToString();
        return db.AuditLogs.AsNoTracking().IgnoreQueryFilters().Include(l => l.Actor)
            .Where(l => l.TargetType == AuditTarget.SharedExpense && l.TargetId == id)
            .OrderByDescending(l => l.CreatedAt).ThenByDescending(l => l.Id).ToListAsync(ct);
    }

    public void Add(SharedExpense expense) => db.SharedExpenses.Add(expense);

    public void AddShare(ExpenseShare share) => db.ExpenseShares.Add(share);

    public void RemoveShare(ExpenseShare share) => db.ExpenseShares.Remove(share);
}
