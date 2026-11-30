namespace RoomMate.Domain.DTO.RequestModel;

/// <summary>
/// Một người tham gia: Value là số tiền (Exact), phần trăm tối đa 2 chữ số thập phân (Percentage), số ngày ở (ByDays);
/// bỏ trống với Equal.
/// </summary>
public record SplitParticipantInput(Guid? MemberId, decimal? Value);

/// <summary>
/// FR-SPL-01: chi tiêu chung. Category: Groceries, Utilities, Household, Other. SplitType: Equal, Exact, Percentage, ByDays.
/// ExpenseDate bỏ trống là hôm nay.
/// </summary>
public record ExpenseRequest(
    string? Title, long? Amount, Guid? PaidByMemberId, DateOnly? ExpenseDate, string? Category, string? SplitType,
    List<SplitParticipantInput>? Participants, string? ReceiptUrl, string? Note);

/// <summary>
/// FR-SPL-02: "Chia cho cả phòng". Bỏ trống thì chia đều cho các thành viên đang ở tại ngày chốt (BR-63); PaidByMemberId bỏ trống thì
/// lấy người đã trả hóa đơn nếu chỉ có một người.
/// </summary>
public record SplitInvoiceRequest(Guid? PaidByMemberId, string? SplitType, List<SplitParticipantInput>? Participants);

/// <summary>FR-SPL-04: mình đã trả ToMemberId số tiền Amount; chờ người nhận xác nhận (BR-65).</summary>
public record SettlementRequest(Guid? ToMemberId, long? Amount, DateOnly? Date, string? Note);

/// <summary>FR-SPL-06: người được nợ nhắc một người đang nợ.</summary>
public record DebtReminderRequest(Guid? MemberId);
