using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;

namespace RoomMate.Presentation.Controllers;

/// <summary>
/// FR-SPL-01 đến FR-SPL-07: chia tiền trong phòng. Chỉ thành viên có tài khoản của lượt thuê (đang ở hoặc đã rời) dùng được (BR-60).
/// Trả nợ (Settlement) dùng chung danh sách và chi tiết với chi tiêu.
/// </summary>
[ApiController]
[Authorize]
public sealed class ExpensesController(IExpenseService expenses) : ControllerBase
{
    /// <summary>Chi tiêu và trả nợ, mới nhất trước, 20 dòng mỗi trang; kind = Expense | Settlement để lọc.</summary>
    [HttpGet("api/tenancies/{tenancyId:guid}/expenses")]
    [ProducesResponseType<PagedResponse<ExpenseResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List(Guid tenancyId, [FromQuery] string? kind, [FromQuery] int page = 1, CancellationToken ct = default) =>
        Ok(await expenses.GetPageAsync(UserId(), tenancyId, kind, page, ct));

    /// <summary>
    /// { title, amount ≥ 1.000, paidByMemberId, expenseDate?, category, splitType: Equal|Exact|Percentage|ByDays,
    /// participants: [{ memberId, value? }], receiptUrl?, note? }. Mỗi phần làm tròn xuống 1.000 đ, phần lẻ vào người trả (BR-62).
    /// </summary>
    [HttpPost("api/tenancies/{tenancyId:guid}/expenses")]
    [ProducesResponseType<ExpenseResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(Guid tenancyId, ExpenseRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await expenses.CreateAsync(UserId(), tenancyId, request, ct));

    /// <summary>FR-SPL-07: tổng chi tiêu theo tháng, theo danh mục trong năm và phần của mình.</summary>
    [HttpGet("api/tenancies/{tenancyId:guid}/expenses/stats")]
    [ProducesResponseType<ExpenseStatsResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Stats(Guid tenancyId, [FromQuery] int? year, CancellationToken ct) =>
        Ok(await expenses.GetStatsAsync(UserId(), tenancyId, year, ct));

    [HttpGet("api/expenses/{id:guid}")]
    [ProducesResponseType<ExpenseResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) => Ok(await expenses.GetAsync(UserId(), id, ct));

    /// <summary>Người tạo sửa; chi tiêu chia hóa đơn chỉ đổi splitType và participants (BR-66).</summary>
    [HttpPut("api/expenses/{id:guid}")]
    [ProducesResponseType<ExpenseResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(Guid id, ExpenseRequest request, CancellationToken ct) => Ok(await expenses.UpdateAsync(UserId(), id, request, ct));

    /// <summary>Người tạo xóa chi tiêu, hoặc người trả hủy khoản trả nợ chưa được xác nhận.</summary>
    [HttpDelete("api/expenses/{id:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await expenses.DeleteAsync(UserId(), id, ct);
        return NoContent();
    }

    /// <summary>BR-66: lịch sử sửa, xóa (ai, lúc nào, giá trị cũ và mới).</summary>
    [HttpGet("api/expenses/{id:guid}/history")]
    [ProducesResponseType<List<ExpenseHistoryItem>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> History(Guid id, CancellationToken ct) => Ok(await expenses.GetHistoryAsync(UserId(), id, ct));

    /// <summary>FR-SPL-02 "Chia cho cả phòng": mặc định chia đều cho người đang ở tại ngày chốt (BR-63).</summary>
    [HttpPost("api/invoices/{invoiceId:guid}/split")]
    [ProducesResponseType<ExpenseResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> SplitInvoice(Guid invoiceId, SplitInvoiceRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await expenses.SplitInvoiceAsync(UserId(), invoiceId, request, ct));

    /// <summary>FR-SPL-03: số dư từng người, gợi ý "A chuyển cho B X đồng" kèm VietQR, các khoản trả nợ chờ xác nhận.</summary>
    [HttpGet("api/tenancies/{tenancyId:guid}/balances")]
    [ProducesResponseType<BalancesResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Balances(Guid tenancyId, CancellationToken ct) => Ok(await expenses.GetBalancesAsync(UserId(), tenancyId, ct));

    /// <summary>Người được nợ nhắc { memberId } đang nợ mình.</summary>
    [HttpPost("api/tenancies/{tenancyId:guid}/balances/remind")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> RemindDebt(Guid tenancyId, DebtReminderRequest request, CancellationToken ct)
    {
        await expenses.RemindDebtAsync(UserId(), tenancyId, request, ct);
        return NoContent();
    }

    /// <summary>FR-SPL-04: mình đã trả { toMemberId, amount, date?, note? }; chờ người nhận xác nhận (BR-65).</summary>
    [HttpPost("api/tenancies/{tenancyId:guid}/settlements")]
    [ProducesResponseType<ExpenseResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Settle(Guid tenancyId, SettlementRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await expenses.CreateSettlementAsync(UserId(), tenancyId, request, ct));

    /// <summary>Người nhận (hoặc người đại diện, khi người nhận chưa có tài khoản) xác nhận đã nhận tiền.</summary>
    [HttpPost("api/settlements/{id:guid}/confirm")]
    [ProducesResponseType<ExpenseResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Confirm(Guid id, CancellationToken ct) => Ok(await expenses.ConfirmSettlementAsync(UserId(), id, ct));

    [HttpPost("api/settlements/{id:guid}/reject")]
    [ProducesResponseType<ExpenseResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Reject(Guid id, CancellationToken ct) => Ok(await expenses.RejectSettlementAsync(UserId(), id, ct));

    /// <summary>Người trả nhắc người nhận xác nhận, sau 7 ngày chờ; mỗi ngày tối đa một lần.</summary>
    [HttpPost("api/settlements/{id:guid}/remind")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> Remind(Guid id, CancellationToken ct)
    {
        await expenses.RemindSettlementAsync(UserId(), id, ct);
        return NoContent();
    }

    private Guid UserId() => Guid.Parse(User.FindFirst("sub")!.Value);
}
