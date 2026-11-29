using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;
using RoomMate.Domain.Enums;

namespace RoomMate.Presentation.Controllers;

/// <summary>
/// FR-INV-01 đến FR-INV-09. Lượt thuê của phòng: chủ trọ lập, gửi, hủy hóa đơn và xác nhận thanh toán; người đại diện gửi chỉ số
/// kèm ảnh; thành viên báo "Tôi đã chuyển khoản". Phòng tự quản: người đại diện lập hóa đơn nhập tay và ghi nhận đã trả (BR-59).
/// </summary>
[ApiController]
[Authorize]
public sealed class InvoicesController(IInvoiceService invoices) : ControllerBase
{
    // ---------- Chỉ số điện nước ----------

    /// <summary>Các kỳ mới nhất trước, kèm lượng điện, nước tiêu thụ (biểu đồ FR-INV-08).</summary>
    [HttpGet("api/tenancies/{tenancyId:guid}/meter-readings")]
    [ProducesResponseType<List<MeterReadingResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Readings(Guid tenancyId, CancellationToken ct) => Ok(await invoices.GetReadingsAsync(UserId(), tenancyId, ct));

    /// <summary>
    /// { period: "2026-11", electricityReading, waterReading?, electricityReplaced?, waterReplaced?, photoUrl?, confirmHighUsage? }.
    /// Tiêu thụ cao bất thường trả 409 HIGH_USAGE_CONFIRMATION_REQUIRED: gửi lại với confirmHighUsage = true.
    /// </summary>
    [HttpPost("api/tenancies/{tenancyId:guid}/meter-readings")]
    [ProducesResponseType<MeterReadingResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> SubmitReading(Guid tenancyId, SubmitMeterReadingRequest request, CancellationToken ct) =>
        Ok(await invoices.SubmitReadingAsync(UserId(), tenancyId, request, ct));

    [HttpPost("api/tenancies/{tenancyId:guid}/meter-readings/{readingId:guid}/confirm")]
    [ProducesResponseType<MeterReadingResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ConfirmReading(Guid tenancyId, Guid readingId, CancellationToken ct) =>
        Ok(await invoices.ConfirmReadingAsync(UserId(), tenancyId, readingId, ct));

    // ---------- Hóa đơn ----------

    /// <summary>Lịch sử hóa đơn, kỳ mới nhất trước (người thuê không thấy bản nháp).</summary>
    [HttpGet("api/tenancies/{tenancyId:guid}/invoices")]
    [ProducesResponseType<List<InvoiceResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List(Guid tenancyId, CancellationToken ct) => Ok(await invoices.GetTenancyInvoicesAsync(UserId(), tenancyId, ct));

    /// <summary>"Lập hóa đơn" kỳ { period }: tạo bản nháp theo chỉ số đã xác nhận và bảng giá của dãy trọ.</summary>
    [HttpPost("api/tenancies/{tenancyId:guid}/invoices")]
    [ProducesResponseType<InvoiceResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(Guid tenancyId, CreateInvoiceRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await invoices.CreateDraftAsync(UserId(), tenancyId, request, ct));

    [HttpGet("api/invoices/{id:guid}")]
    [ProducesResponseType<InvoiceResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) => Ok(await invoices.GetAsync(UserId(), id, ct));

    /// <summary>Sửa bản nháp: { rentAmount?, note?, items: [{ type: Other|Discount, description, amount }] } thay mọi dòng nhập tay.</summary>
    [HttpPut("api/invoices/{id:guid}")]
    [ProducesResponseType<InvoiceResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(Guid id, UpdateInvoiceRequest request, CancellationToken ct) =>
        Ok(await invoices.UpdateDraftAsync(UserId(), id, request, ct));

    /// <summary>Gửi hóa đơn: hạn thanh toán = hôm nay + số ngày của lượt thuê; báo cho các thành viên.</summary>
    [HttpPost("api/invoices/{id:guid}/send")]
    [ProducesResponseType<InvoiceResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> SendInvoice(Guid id, CancellationToken ct) => Ok(await invoices.SendAsync(UserId(), id, ct));

    /// <summary>Hủy bản nháp, hoặc hóa đơn đã gửi khi chưa có khoản thanh toán nào được xác nhận (BR-57).</summary>
    [HttpPost("api/invoices/{id:guid}/cancel")]
    [ProducesResponseType<InvoiceResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken ct) => Ok(await invoices.CancelAsync(UserId(), id, ct));

    // ---------- Thanh toán ----------

    /// <summary>"Tôi đã chuyển khoản": { amount?, proofImageUrl? }, chờ chủ trọ xác nhận.</summary>
    [HttpPost("api/invoices/{id:guid}/payments")]
    [ProducesResponseType<InvoiceResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ReportPayment(Guid id, ReportPaymentRequest request, CancellationToken ct) =>
        Ok(await invoices.ReportPaymentAsync(UserId(), id, request, ct));

    /// <summary>Chủ trọ xác nhận đã nhận: { amount? } là số thực nhận (xác nhận một phần).</summary>
    [HttpPost("api/invoices/{id:guid}/payments/{paymentId:guid}/confirm")]
    [ProducesResponseType<InvoiceResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ConfirmPayment(Guid id, Guid paymentId, ConfirmPaymentRequest request, CancellationToken ct) =>
        Ok(await invoices.ConfirmPaymentAsync(UserId(), id, paymentId, request, ct));

    [HttpPost("api/invoices/{id:guid}/payments/{paymentId:guid}/reject")]
    [ProducesResponseType<InvoiceResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> RejectPayment(Guid id, Guid paymentId, CancellationToken ct) =>
        Ok(await invoices.RejectPaymentAsync(UserId(), id, paymentId, ct));

    /// <summary>Ghi nhận tiền mặt { amount? } (mặc định số còn lại); phòng tự quản dùng để đánh dấu đã thanh toán.</summary>
    [HttpPost("api/invoices/{id:guid}/payments/cash")]
    [ProducesResponseType<InvoiceResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Cash(Guid id, ConfirmPaymentRequest request, CancellationToken ct) =>
        Ok(await invoices.RecordCashAsync(UserId(), id, request, ct));

    /// <summary>FR-INV-09: tổng tiền theo tháng trong năm và các hóa đơn còn nợ.</summary>
    [HttpGet("api/landlord/income")]
    [Authorize(Roles = UserRole.Landlord)]
    [ProducesResponseType<LandlordIncomeResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Income([FromQuery] int? year, CancellationToken ct) => Ok(await invoices.GetIncomeAsync(UserId(), year, ct));

    private Guid UserId() => Guid.Parse(User.FindFirst("sub")!.Value);
}
