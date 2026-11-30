using RoomMate.Application.Services;
using RoomMate.Domain.Enums;

namespace RoomMate.Tests;

/// <summary>BR-61, BR-62, BR-64: phép chia tiền và gợi ý chuyển khoản, không cần database.</summary>
public sealed class SplitCalculatorTests
{
    private static readonly Guid A = Guid.NewGuid(), B = Guid.NewGuid(), C = Guid.NewGuid(), D = Guid.NewGuid();

    private static List<SplitInput> Of(params (Guid Id, decimal? Value)[] items) => items.Select(x => new SplitInput(x.Id, x.Value)).ToList();

    [Fact]
    public void Equal_rounds_down_to_1000_and_gives_the_remainder_to_the_payer()
    {
        Assert.Equal([33_000L, 34_000, 33_000], SplitCalculator.Split(100_000, SplitType.Equal, Of((A, null), (B, null), (C, null)), B));
        // Người trả không tham gia: phần lẻ vào người đầu tiên trong danh sách.
        Assert.Equal([34_000L, 33_000, 33_000], SplitCalculator.Split(100_000, SplitType.Equal, Of((A, null), (B, null), (C, null)), D));
        // Số tiền lẻ dưới 1.000 đ cũng vào người trả.
        Assert.Equal([5_000L, 5_500], SplitCalculator.Split(10_500, SplitType.Equal, Of((A, null), (B, null)), B));
    }

    [Fact]
    public void By_days_matches_the_srs_example_and_rounds_down()
    {
        // SRS mục 9: 3.000.000 đ, A 30 ngày, B 30 ngày, C 15 ngày.
        Assert.Equal([1_200_000L, 1_200_000, 600_000], SplitCalculator.Split(3_000_000, SplitType.ByDays, Of((A, 30), (B, 30), (C, 15)), A));
        // 1.000.000 đ theo 10, 10, 11 ngày: 322.580 → 322.000, 354.838 → 354.000; lẻ 2.000 đ vào người trả C.
        Assert.Equal([322_000L, 322_000, 356_000], SplitCalculator.Split(1_000_000, SplitType.ByDays, Of((A, 10), (B, 10), (C, 11)), C));
        // Người ở 0 ngày không phải trả.
        Assert.Equal([0L, 500_000], SplitCalculator.Split(500_000, SplitType.ByDays, Of((A, 0), (B, 20)), B));
    }

    [Fact]
    public void Percentage_and_exact_follow_the_same_rounding()
    {
        Assert.Equal([34_000L, 33_000, 33_000], SplitCalculator.Split(100_000, SplitType.Percentage, Of((A, 33.33m), (B, 33.33m), (C, 33.34m)), A));
        Assert.Equal([70_000L, 30_000], SplitCalculator.Split(100_000, SplitType.Percentage, Of((A, 70), (B, 30)), D));
        // Số tiền cụ thể cũng làm tròn xuống 1.000 đ, phần lẻ vào người trả.
        Assert.Equal([20_500L, 25_000], SplitCalculator.Split(45_500, SplitType.Exact, Of((A, 20_000), (B, 25_500)), A));
        Assert.Equal([0L, 45_000], SplitCalculator.Split(45_000, SplitType.Exact, Of((A, 0), (B, 45_000)), B));
    }

    [Theory]
    [InlineData(SplitType.Percentage, 50, 49.99)]
    [InlineData(SplitType.Percentage, 50, 50.001)]
    [InlineData(SplitType.Percentage, -10, 110)]
    [InlineData(SplitType.Exact, 60_000, 39_999)]
    [InlineData(SplitType.Exact, 100_000.5, -0.5)]
    [InlineData(SplitType.ByDays, 0, 0)]
    [InlineData(SplitType.ByDays, 1.5, 3)]
    [InlineData(SplitType.ByDays, 367, 1)]
    public void Wrong_values_are_rejected(string type, double a, double b) =>
        Assert.Throws<ArgumentException>(() => SplitCalculator.Split(100_000, type, Of((A, (decimal)a), (B, (decimal)b)), A));

    [Fact]
    public void Missing_duplicate_or_unknown_input_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => SplitCalculator.Split(100_000, SplitType.Equal, [], A));
        Assert.Throws<ArgumentException>(() => SplitCalculator.Split(100_000, SplitType.Equal, Of((A, null), (A, null)), A));
        Assert.Throws<ArgumentException>(() => SplitCalculator.Split(100_000, "Random", Of((A, null)), A));
        Assert.Throws<ArgumentException>(() => SplitCalculator.Split(0, SplitType.Equal, Of((A, null)), A));
        Assert.Throws<ArgumentException>(() => SplitCalculator.Split(100_000, SplitType.Exact, Of((A, null), (B, 100_000)), A));
    }

    /// <summary>2.000 phép chia ngẫu nhiên: tổng luôn đúng bằng số tiền, không phần nào âm, chỉ người nhận phần lẻ lệch quá 1.000 đ.</summary>
    [Fact]
    public void Random_splits_always_add_up_to_the_amount()
    {
        var random = new Random(20261129);
        for (var run = 0; run < 2000; run++)
        {
            var n = random.Next(1, 11);
            var ids = Enumerable.Range(0, n).Select(_ => Guid.NewGuid()).ToList();
            var amount = random.NextInt64(1_000, 50_000_000);
            var payer = random.Next(3) == 0 ? Guid.NewGuid() : ids[random.Next(n)];
            var type = new[] { SplitType.Equal, SplitType.Exact, SplitType.Percentage, SplitType.ByDays }[random.Next(4)];
            List<decimal?> values = type switch
            {
                SplitType.Exact => Parts(amount, n, random).Select(x => (decimal?)x).ToList(),
                SplitType.Percentage => Parts(10_000, n, random).Select(x => (decimal?)(x / 100m)).ToList(),
                SplitType.ByDays => Enumerable.Range(0, n).Select(i => (decimal?)(i == 0 ? random.Next(1, 32) : random.Next(0, 32))).ToList(),
                _ => Enumerable.Repeat<decimal?>(null, n).ToList(),
            };
            var shares = SplitCalculator.Split(amount, type, ids.Select((id, i) => new SplitInput(id, values[i])).ToList(), payer);

            Assert.Equal(amount, shares.Sum());
            Assert.All(shares, s => Assert.True(s >= 0));
            var remainderAt = ids.IndexOf(payer) is var p and >= 0 ? p : 0;
            for (var i = 0; i < n; i++)
                if (i != remainderAt) Assert.Equal(0, shares[i] % 1000);
        }

        // Chia số nguyên total thành n phần không âm, ngẫu nhiên, tổng đúng bằng total.
        static List<long> Parts(long total, int n, Random random)
        {
            var cuts = Enumerable.Range(0, n - 1).Select(_ => random.NextInt64(0, total + 1)).Order().ToList();
            var bounds = new List<long> { 0 }.Concat(cuts).Append(total).ToList();
            return Enumerable.Range(0, n).Select(i => bounds[i + 1] - bounds[i]).ToList();
        }
    }

    [Fact]
    public void Transfers_pair_the_biggest_debtor_with_the_biggest_creditor()
    {
        Assert.Equal([new Transfer(B, A, 30_000), new Transfer(C, A, 20_000)],
            SplitCalculator.SuggestTransfers([(A, 50_000), (B, -30_000), (C, -20_000)]));
        Assert.Equal([new Transfer(C, A, 60_000), new Transfer(D, B, 30_000), new Transfer(D, A, 10_000)],
            SplitCalculator.SuggestTransfers([(A, 70_000), (B, 30_000), (C, -60_000), (D, -40_000)]));
        Assert.Empty(SplitCalculator.SuggestTransfers([(A, 0), (B, 0)]));
        Assert.Throws<InvalidOperationException>(() => SplitCalculator.SuggestTransfers([(A, 10), (B, -5)]));
    }

    /// <summary>Gợi ý luôn đưa mọi số dư về 0, với không quá n - 1 lần chuyển.</summary>
    [Fact]
    public void Random_transfers_settle_everyone()
    {
        var random = new Random(7);
        for (var run = 0; run < 1000; run++)
        {
            var n = random.Next(2, 11);
            var balances = Enumerable.Range(0, n - 1).Select(_ => (Guid.NewGuid(), random.NextInt64(-5_000_000, 5_000_001))).ToList();
            balances.Add((Guid.NewGuid(), -balances.Sum(b => b.Item2)));
            var transfers = SplitCalculator.SuggestTransfers(balances);

            Assert.True(transfers.Count <= n - 1);
            Assert.All(transfers, t => Assert.True(t.Amount > 0));
            var left = balances.ToDictionary(b => b.Item1, b => b.Item2);
            foreach (var t in transfers)
            {
                left[t.From] += t.Amount;
                left[t.To] -= t.Amount;
            }
            Assert.All(left.Values, v => Assert.Equal(0, v));
        }
    }
}
