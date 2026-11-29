using Microsoft.EntityFrameworkCore;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Domain.Entities;
using RoomMate.Domain.Enums;
using RoomMate.Infrastructure.DBContext;

namespace RoomMate.Infrastructure.Repositories;

public sealed class InvoiceRepository(AppDbContext db) : IInvoiceRepository
{
    private static readonly string[] Unpaid = [InvoiceStatus.Sent, InvoiceStatus.PartiallyPaid, InvoiceStatus.Overdue];

    public Task<List<MeterReading>> GetReadingsAsync(Guid tenancyId, CancellationToken ct) =>
        db.MeterReadings.IgnoreQueryFilters().Include(r => r.SubmittedBy).Where(r => r.TenancyId == tenancyId).ToListAsync(ct);

    public Task<Invoice?> GetAsync(Guid invoiceId, CancellationToken ct) =>
        db.Invoices.Include(i => i.InvoiceItems).Include(i => i.InvoicePayments).ThenInclude(p => p.PayerMember)
            .AsSplitQuery().FirstOrDefaultAsync(i => i.Id == invoiceId, ct);

    public Task<bool> ExistsAsync(Guid tenancyId, DateOnly period, bool includeCancelled, CancellationToken ct) =>
        db.Invoices.AnyAsync(i => i.TenancyId == tenancyId && i.Period == period && (includeCancelled || i.Status != InvoiceStatus.Cancelled), ct);

    public Task<List<Invoice>> GetForTenancyAsync(Guid tenancyId, CancellationToken ct) =>
        db.Invoices.AsNoTracking().Where(i => i.TenancyId == tenancyId)
            .OrderByDescending(i => i.Period).ThenByDescending(i => i.CreatedAt).ToListAsync(ct);

    public async Task<List<(Guid TenancyId, Guid LandlordId)>> GetDueForDraftAsync(DateOnly period, int day, CancellationToken ct)
    {
        // Đã hủy hóa đơn kỳ này thì không tự lập lại: chủ trọ tự bấm "Lập hóa đơn".
        var rows = await db.Tenancies.Where(t => t.Status == TenancyStatus.Active && t.RoomId != null && t.BillingDay <= day
                && t.MeterReadings.Any(r => r.Period == period && !r.IsInitial && r.Status == MeterReadingStatus.Confirmed)
                && !t.Invoices.Any(i => i.Period == period))
            .Select(t => new { t.Id, LandlordId = t.LandlordId!.Value }).ToListAsync(ct);
        return rows.Select(r => (r.Id, r.LandlordId)).ToList();
    }

    public Task<int> MarkOverdueAsync(DateOnly today, CancellationToken ct) =>
        db.Invoices.Where(i => (i.Status == InvoiceStatus.Sent || i.Status == InvoiceStatus.PartiallyPaid) && i.DueDate < today)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.Status, InvoiceStatus.Overdue), ct);

    public Task<List<Invoice>> GetReminderCandidatesAsync(DateOnly today, CancellationToken ct) =>
        db.Invoices.IgnoreQueryFilters()
            .Include(i => i.Tenancy).ThenInclude(t => t.TenancyMembers)
            .Where(i => Unpaid.Contains(i.Status) && i.DueDate <= today.AddDays(1) && (i.LastReminderDate == null || i.LastReminderDate < today))
            .AsSplitQuery()
            .ToListAsync(ct);

    public Task<List<Invoice>> GetLandlordInvoicesAsync(Guid landlordId, int year, CancellationToken ct) =>
        db.Invoices.AsNoTracking().Where(i => i.Tenancy.LandlordId == landlordId && i.Period.Year == year
                && i.Status != InvoiceStatus.Draft && i.Status != InvoiceStatus.Cancelled)
            .ToListAsync(ct);

    public Task<List<InvoicePayment>> GetLandlordConfirmedPaymentsAsync(Guid landlordId, DateTime from, DateTime to, CancellationToken ct) =>
        db.InvoicePayments.AsNoTracking().Where(p => p.Invoice.Tenancy.LandlordId == landlordId && p.Status == PaymentStatus.Confirmed
                && p.ConfirmedAt >= from && p.ConfirmedAt < to)
            .ToListAsync(ct);

    public Task<List<Invoice>> GetLandlordUnpaidAsync(Guid landlordId, CancellationToken ct) =>
        db.Invoices.AsNoTracking().Include(i => i.Tenancy)
            .Where(i => i.Tenancy.LandlordId == landlordId && Unpaid.Contains(i.Status))
            .OrderBy(i => i.DueDate).ToListAsync(ct);

    public void Add(Invoice invoice) => db.Invoices.Add(invoice);

    public void AddItem(InvoiceItem item) => db.InvoiceItems.Add(item);

    public void RemoveItem(InvoiceItem item) => db.InvoiceItems.Remove(item);

    public void AddPayment(InvoicePayment payment) => db.InvoicePayments.Add(payment);
}
