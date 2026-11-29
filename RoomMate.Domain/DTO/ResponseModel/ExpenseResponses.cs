using System.Text.Json;

namespace RoomMate.Domain.DTO.ResponseModel;

/// <summary>Một thành viên của lượt thuê; UserId null là thành viên tạm chưa có tài khoản.</summary>
public record MemberRef(Guid MemberId, Guid? UserId, string DisplayName, string? AvatarUrl);

public record ExpenseShareResponse(MemberRef Member, long Amount, decimal? Percentage, short? DaysStayed);

/// <summary>
/// Kind: Expense (chi tiêu chung, chia hóa đơn) hoặc Settlement (trả nợ: PaidBy trả cho người duy nhất trong Shares).
/// Status: chi tiêu luôn Confirmed; trả nợ Pending, Confirmed hoặc Rejected (BR-65).
/// </summary>
public record ExpenseResponse(
    Guid Id, string Kind, string? Title, string? Category, long Amount, MemberRef PaidBy, DateOnly Date, string? SplitType,
    List<ExpenseShareResponse> Shares, Guid? InvoiceId, string? ReceiptUrl, string? Note, string Status, DateTime? ConfirmedAt,
    PersonSummary CreatedBy, bool CanEdit, bool CanConfirm, DateTime CreatedAt, DateTime UpdatedAt);

/// <summary>BR-64: dương là được nợ, âm là đang nợ.</summary>
public record MemberBalance(MemberRef Member, long Balance);

/// <summary>Gợi ý From chuyển cho To; VietQr có khi người nhận đã khai báo tài khoản nhận tiền (FR-SPL-03).</summary>
public record TransferSuggestion(MemberRef From, MemberRef To, long Amount, VietQrResponse? VietQr);

/// <summary>FR-SPL-03: số dư từng người, gợi ý chuyển khoản ít lần nhất, các khoản trả nợ đang chờ xác nhận.</summary>
public record BalancesResponse(long MyBalance, List<MemberBalance> Members, List<TransferSuggestion> Suggestions, List<ExpenseResponse> PendingSettlements);

/// <summary>BR-66: một lần sửa hoặc xóa: ai, lúc nào, giá trị cũ và mới.</summary>
public record ExpenseHistoryItem(Guid Id, PersonSummary Actor, string Action, string? Reason, JsonElement? OldData, JsonElement? NewData, DateTime CreatedAt);

public record AmountByKey(string Key, long Amount);

/// <summary>FR-SPL-07: tổng chi tiêu (không tính trả nợ) theo tháng và theo danh mục trong năm, cùng phần của mình.</summary>
public record ExpenseStatsResponse(int Year, long Total, long MyShare, List<AmountByKey> ByMonth, List<AmountByKey> ByCategory);
