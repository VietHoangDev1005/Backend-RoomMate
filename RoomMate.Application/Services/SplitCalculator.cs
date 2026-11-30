using RoomMate.Domain.Enums;

namespace RoomMate.Application.Services;

/// <summary>Một người tham gia chia tiền. Value: số tiền (Exact), phần trăm (Percentage), số ngày ở (ByDays); Equal bỏ qua.</summary>
public record SplitInput(Guid MemberId, decimal? Value);

/// <summary>Một khoản chuyển gợi ý: From trả To số tiền Amount.</summary>
public record Transfer(Guid From, Guid To, long Amount);

/// <summary>
/// Tính tiền chia (BR-61, BR-62) và gợi ý chuyển khoản (BR-64). Chỉ dùng số nguyên (VNĐ), không dùng số thực để không lệch đồng nào.
/// </summary>
public static class SplitCalculator
{
    public const long Unit = 1000;

    /// <summary>
    /// BR-61: Equal chia đều; Exact theo số tiền (tổng phải bằng amount); Percentage theo phần trăm (tổng 100, tối đa 2 chữ số thập phân);
    /// ByDays theo số ngày ở (phần = amount × ngày / tổng ngày). BR-62: mỗi phần làm tròn xuống 1.000 đ, phần lẻ còn lại cộng vào người trả
    /// nếu người trả có tham gia, không thì cộng vào người tham gia đầu tiên. Trả về phần của từng người theo đúng thứ tự đầu vào.
    /// Đầu vào sai ném ArgumentException với tên trường để báo lỗi.
    /// </summary>
    public static List<long> Split(long amount, string splitType, IReadOnlyList<SplitInput> participants, Guid payerMemberId)
    {
        if (amount <= 0) throw new ArgumentException("Amount must be positive.", "amount");
        if (participants.Count == 0) throw new ArgumentException("Choose at least one participant.", "participants");
        if (participants.Select(p => p.MemberId).Distinct().Count() != participants.Count)
            throw new ArgumentException("Each participant can appear only once.", "participants");

        var shares = splitType switch
        {
            SplitType.Equal => participants.Select(_ => Floor(amount / participants.Count)).ToList(),
            SplitType.Exact => Exact(amount, participants),
            SplitType.Percentage => Weighted(amount, participants, scale: 100, total: 100 * 100, "Percentages must add up to exactly 100."),
            SplitType.ByDays => Weighted(amount, participants, scale: 1, total: null, null),
            _ => throw new ArgumentException("Unknown split type.", "splitType"),
        };

        // BR-62: phần lẻ (luôn ≥ 0 vì mọi phần đều làm tròn xuống) cộng vào người trả, hoặc người đầu tiên.
        var remainder = amount - shares.Sum();
        var payerIndex = participants.ToList().FindIndex(p => p.MemberId == payerMemberId);
        shares[payerIndex < 0 ? 0 : payerIndex] += remainder;
        return shares;
    }

    /// <summary>
    /// BR-64: lặp lại việc ghép người nợ nhiều nhất với người được nợ nhiều nhất, chuyển số nhỏ hơn trong hai số, tới khi mọi số dư
    /// bằng 0. Bằng nhau thì xét theo thứ tự đầu vào cho kết quả ổn định. Tổng số dư phải bằng 0.
    /// </summary>
    public static List<Transfer> SuggestTransfers(IReadOnlyList<(Guid MemberId, long Balance)> balances)
    {
        if (balances.Sum(b => b.Balance) != 0) throw new InvalidOperationException("Balances must add up to zero.");
        var left = balances.Select((b, i) => (b.MemberId, b.Balance, Order: i)).ToList();
        var transfers = new List<Transfer>();
        while (true)
        {
            var debtor = left.Where(b => b.Balance < 0).OrderBy(b => b.Balance).ThenBy(b => b.Order).FirstOrDefault();
            var creditor = left.Where(b => b.Balance > 0).OrderByDescending(b => b.Balance).ThenBy(b => b.Order).FirstOrDefault();
            if (debtor.Balance == 0 || creditor.Balance == 0) break;
            var pay = Math.Min(-debtor.Balance, creditor.Balance);
            transfers.Add(new Transfer(debtor.MemberId, creditor.MemberId, pay));
            left[debtor.Order] = debtor with { Balance = debtor.Balance + pay };
            left[creditor.Order] = creditor with { Balance = creditor.Balance - pay };
        }
        return transfers;
    }

    private static long Floor(long value) => value / Unit * Unit;

    private static List<long> Exact(long amount, IReadOnlyList<SplitInput> participants)
    {
        var values = new List<long>();
        foreach (var p in participants)
        {
            if (p.Value is not { } v || v < 0 || v != decimal.Truncate(v) || v > amount)
                throw new ArgumentException("Each amount must be a whole number of VND between 0 and the expense amount.", "participants");
            values.Add((long)v);
        }
        if (values.Sum() != amount) throw new ArgumentException("The amounts must add up to the expense amount.", "participants");
        return values.Select(Floor).ToList();
    }

    /// <summary>Phần = amount × trọng số / tổng trọng số, làm tròn xuống 1.000 đ. Phần trăm nhân 100 để thành số nguyên (2 chữ số thập phân).</summary>
    private static List<long> Weighted(long amount, IReadOnlyList<SplitInput> participants, int scale, long? total, string? totalError)
    {
        var weights = new List<long>();
        foreach (var p in participants)
        {
            var w = (p.Value ?? -1) * scale;
            if (w < 0 || w != decimal.Truncate(w) || (scale == 1 && w > 366) || (scale == 100 && w > 100 * 100))
                throw new ArgumentException(scale == 100
                    ? "Each percentage must be between 0 and 100 with at most 2 decimals."
                    : "Each number of days must be a whole number between 0 and 366.", "participants");
            weights.Add((long)w);
        }
        var sum = weights.Sum();
        if (total is { } t && sum != t) throw new ArgumentException(totalError, "participants");
        if (sum == 0) throw new ArgumentException("At least one participant must have more than 0 days.", "participants");
        // amount ≤ 1e9, trọng số ≤ 1e4: tích ≤ 1e13, nằm trong long.
        return weights.Select(w => amount * w / sum / Unit * Unit).ToList();
    }
}
