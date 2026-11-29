using RoomMate.Domain.Entities;

namespace RoomMate.Application.RepositoryInterfaces;

/// <summary>Chỉ số điện nước, hóa đơn và thanh toán (FR-INV, BR-52 đến BR-58).</summary>
public interface IInvoiceRepository
{
    /// <summary>Mọi chỉ số của lượt thuê kèm người gửi, có theo dõi thay đổi.</summary>
    Task<List<MeterReading>> GetReadingsAsync(Guid tenancyId, CancellationToken ct);

    /// <summary>Hóa đơn kèm các dòng và khoản thanh toán (người trả), có theo dõi thay đổi.</summary>
    Task<Invoice?> GetAsync(Guid invoiceId, CancellationToken ct);

    /// <summary>BR-55: đã có hóa đơn kỳ này (không tính hóa đơn đã hủy, trừ khi includeCancelled).</summary>
    Task<bool> ExistsAsync(Guid tenancyId, DateOnly period, bool includeCancelled, CancellationToken ct);

    /// <summary>Hóa đơn của lượt thuê, kỳ mới nhất trước.</summary>
    Task<List<Invoice>> GetForTenancyAsync(Guid tenancyId, CancellationToken ct);

    /// <summary>FR-INV-02: lượt thuê của phòng đã tới ngày chốt kỳ này, có chỉ số đã xác nhận và chưa có hóa đơn kỳ này.</summary>
    Task<List<(Guid TenancyId, Guid LandlordId)>> GetDueForDraftAsync(DateOnly period, int day, CancellationToken ct);

    /// <summary>BR-53: hóa đơn đã gửi quá hạn mà chưa trả đủ chuyển Quá hạn; trả về số hóa đơn đổi.</summary>
    Task<int> MarkOverdueAsync(DateOnly today, CancellationToken ct);

    /// <summary>Hóa đơn chưa trả đủ, hạn từ ngày mai trở về trước, hôm nay chưa nhắc; kèm lượt thuê và thành viên.</summary>
    Task<List<Invoice>> GetReminderCandidatesAsync(DateOnly today, CancellationToken ct);

    /// <summary>FR-INV-09: hóa đơn đã gửi của chủ trọ có kỳ trong năm, kèm lượt thuê.</summary>
    Task<List<Invoice>> GetLandlordInvoicesAsync(Guid landlordId, int year, CancellationToken ct);

    /// <summary>Khoản đã xác nhận của chủ trọ có thời điểm xác nhận trong khoảng [from, to).</summary>
    Task<List<InvoicePayment>> GetLandlordConfirmedPaymentsAsync(Guid landlordId, DateTime from, DateTime to, CancellationToken ct);

    /// <summary>FR-INV-09: hóa đơn còn nợ (đã gửi, trả một phần, quá hạn) của chủ trọ, kèm lượt thuê.</summary>
    Task<List<Invoice>> GetLandlordUnpaidAsync(Guid landlordId, CancellationToken ct);

    void Add(Invoice invoice);

    void AddItem(InvoiceItem item);

    void RemoveItem(InvoiceItem item);

    void AddPayment(InvoicePayment payment);
}
