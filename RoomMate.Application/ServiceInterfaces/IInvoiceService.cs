using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;

namespace RoomMate.Application.ServiceInterfaces;

/// <summary>FR-INV-01 đến FR-INV-09: chỉ số điện nước, hóa đơn tháng, thanh toán, nhắc hạn, thống kê thu.</summary>
public interface IInvoiceService
{
    Task<List<MeterReadingResponse>> GetReadingsAsync(Guid userId, Guid tenancyId, CancellationToken ct);

    Task<MeterReadingResponse> SubmitReadingAsync(Guid userId, Guid tenancyId, SubmitMeterReadingRequest request, CancellationToken ct);

    Task<MeterReadingResponse> ConfirmReadingAsync(Guid userId, Guid tenancyId, Guid readingId, CancellationToken ct);

    Task<List<InvoiceResponse>> GetTenancyInvoicesAsync(Guid userId, Guid tenancyId, CancellationToken ct);

    Task<InvoiceResponse> GetAsync(Guid userId, Guid invoiceId, CancellationToken ct);

    Task<InvoiceResponse> CreateDraftAsync(Guid userId, Guid tenancyId, CreateInvoiceRequest request, CancellationToken ct);

    Task<InvoiceResponse> UpdateDraftAsync(Guid userId, Guid invoiceId, UpdateInvoiceRequest request, CancellationToken ct);

    Task<InvoiceResponse> SendAsync(Guid userId, Guid invoiceId, CancellationToken ct);

    Task<InvoiceResponse> CancelAsync(Guid userId, Guid invoiceId, CancellationToken ct);

    Task<InvoiceResponse> ReportPaymentAsync(Guid userId, Guid invoiceId, ReportPaymentRequest request, CancellationToken ct);

    Task<InvoiceResponse> ConfirmPaymentAsync(Guid userId, Guid invoiceId, Guid paymentId, ConfirmPaymentRequest request, CancellationToken ct);

    Task<InvoiceResponse> RejectPaymentAsync(Guid userId, Guid invoiceId, Guid paymentId, CancellationToken ct);

    Task<InvoiceResponse> RecordCashAsync(Guid userId, Guid invoiceId, ConfirmPaymentRequest request, CancellationToken ct);

    Task<LandlordIncomeResponse> GetIncomeAsync(Guid landlordId, int? year, CancellationToken ct);

    /// <summary>Job: tự lập hóa đơn nháp vào ngày chốt, chuyển Quá hạn, nhắc hạn thanh toán.</summary>
    Task<(int Drafts, int Overdue, int Reminders)> RunScheduledAsync(CancellationToken ct);
}
