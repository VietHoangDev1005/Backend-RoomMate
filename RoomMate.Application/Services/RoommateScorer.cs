using System.Globalization;
using RoomMate.Domain.Entities;
using RoomMate.Domain.Enums;

namespace RoomMate.Application.Services;

/// <summary>Một tiêu chí của điểm hợp nhau; Points chưa làm tròn.</summary>
public sealed record RoommateScoreItem(string Criterion, decimal Points, int MaxPoints, string MyValue, string TheirValue)
{
    public bool IsSame => Points == MaxPoints;
}

/// <summary>Total = tổng 8 tiêu chí làm tròn (0 - 100); Items theo đúng thứ tự bảng 12.5a.</summary>
public sealed record RoommateScoreResult(int Total, IReadOnlyList<RoommateScoreItem> Items);

/// <summary>
/// BR-42 (lọc cứng) và BR-43 (điểm hợp nhau, bảng 12.5a của SRS). Hàm thuần, không đọc database hay đồng hồ, để gợi ý, chi tiết,
/// lời mời, job thông báo và unit test dùng chung. Hồ sơ truyền vào phải nạp kèm User (lấy giới tính).
/// Lọc cứng ở database (RoommateRepository) phải viết đúng như <see cref="IsMatch"/>.
/// </summary>
public static class RoommateScorer
{
    public const string SleepScheduleCriterion = "SleepSchedule";
    public const string CleanlinessCriterion = "Cleanliness";
    public const string SmokingCriterion = "Smoking";
    public const string PetsCriterion = "Pets";
    public const string NoiseToleranceCriterion = "NoiseTolerance";
    public const string GuestFrequencyCriterion = "GuestFrequency";
    public const string BudgetCriterion = "Budget";
    public const string MoveInDateCriterion = "MoveInDate";

    private static readonly string[] SleepOrder = [SleepSchedule.Early, SleepSchedule.Normal, SleepSchedule.Late];
    private static readonly string[] GuestOrder = [GuestFrequency.Rarely, GuestFrequency.Sometimes, GuestFrequency.Often];

    /// <summary>
    /// BR-42: A và B chỉ được gợi ý cho nhau khi (a) giới tính mỗi người hợp mong muốn của người kia, (b) hai khoảng ngân sách
    /// giao nhau (chạm ở biên vẫn tính), (c) cùng tỉnh và (cùng trường hoặc có chung ít nhất một xã/phường).
    /// Không xét bật/tắt, tạm ẩn, chặn: các điều kiện đó lọc riêng.
    /// </summary>
    public static bool IsMatch(RoommateProfile a, RoommateProfile b) =>
        GenderFits(a.User.Gender, b.PreferredGender) && GenderFits(b.User.Gender, a.PreferredGender)
        && BudgetsOverlap(a, b)
        && a.ProvinceCode == b.ProvinceCode
        && ((a.CampusId is not null && a.CampusId == b.CampusId) || a.PreferredWardIds.Intersect(b.PreferredWardIds).Any());

    /// <summary>"Any" hợp mọi giới tính; giới tính Other (hoặc chưa khai) chỉ hợp "Any".</summary>
    public static bool GenderFits(string? gender, string preferredGender) =>
        preferredGender == PreferredGender.Any || (gender is not null && gender == preferredGender);

    public static bool BudgetsOverlap(RoommateProfile a, RoommateProfile b) => a.BudgetMin <= b.BudgetMax && b.BudgetMin <= a.BudgetMax;

    /// <summary>BR-43: điểm của cặp nhìn từ <paramref name="me"/> (MyValue là của me). Điểm đối xứng: đổi chỗ hai người vẫn ra cùng điểm.</summary>
    public static RoommateScoreResult Score(RoommateProfile me, RoommateProfile them)
    {
        var items = new List<RoommateScoreItem>
        {
            new(SleepScheduleCriterion, Steps(SleepOrder, me.SleepSchedule, them.SleepSchedule) switch { 0 => 20, 1 => 10, _ => 0 }, 20,
                me.SleepSchedule, them.SleepSchedule),
            new(CleanlinessCriterion, Math.Max(0, 20 - 5 * Math.Abs(me.Cleanliness - them.Cleanliness)), 20,
                Text(me.Cleanliness), Text(them.Cleanliness)),
            new(SmokingCriterion, me.Smokes == them.Smokes ? 15 : 0, 15, Text(me.Smokes), Text(them.Smokes)),
            // Một người có thú cưng mà người kia không chấp nhận (xét cả hai chiều) thì 0.
            new(PetsCriterion, (me.HasPet && !them.AcceptsPet) || (them.HasPet && !me.AcceptsPet) ? 0 : 10, 10, Pets(me), Pets(them)),
            new(NoiseToleranceCriterion, Math.Max(0m, 10m - 2.5m * Math.Abs(me.NoiseTolerance - them.NoiseTolerance)), 10,
                Text(me.NoiseTolerance), Text(them.NoiseTolerance)),
            new(GuestFrequencyCriterion, Steps(GuestOrder, me.GuestFrequency, them.GuestFrequency) switch { 0 => 10, 1 => 5, _ => 0 }, 10,
                me.GuestFrequency, them.GuestFrequency),
            new(BudgetCriterion, BudgetPoints(me, them), 10, Budget(me), Budget(them)),
            new(MoveInDateCriterion, Math.Abs(me.MoveInDate.DayNumber - them.MoveInDate.DayNumber) switch { <= 14 => 5, <= 30 => 2, _ => 0 }, 5,
                Text(me.MoveInDate), Text(them.MoveInDate)),
        };
        var total = (int)Math.Round(items.Sum(i => i.Points), MidpointRounding.AwayFromZero);
        return new RoommateScoreResult(total, items);
    }

    /// <summary>
    /// 10 × độ dài phần giao / độ dài khoảng hẹp hơn; khoảng hẹp hơn dài 0 (min = max) thì 10. Lọc cứng (b) bảo đảm có giao nhau;
    /// trang chi tiết không bắt buộc qua lọc cứng nên hai khoảng rời nhau được 0 thay vì điểm âm.
    /// Tính bằng decimal để các mốc .5 (ví dụ 3,5) không bị sai số làm tròn của double.
    /// </summary>
    private static decimal BudgetPoints(RoommateProfile a, RoommateProfile b)
    {
        var overlap = Math.Min(a.BudgetMax, b.BudgetMax) - Math.Max(a.BudgetMin, b.BudgetMin);
        if (overlap < 0) return 0;
        var narrower = Math.Min(a.BudgetMax - a.BudgetMin, b.BudgetMax - b.BudgetMin);
        return narrower == 0 ? 10 : 10m * overlap / narrower;
    }

    /// <summary>Số bậc lệch giữa hai giá trị trong thang có thứ tự (giá trị lạ coi như lệch tối đa).</summary>
    private static int Steps(string[] order, string a, string b)
    {
        int i = Array.IndexOf(order, a), j = Array.IndexOf(order, b);
        return i < 0 || j < 0 ? order.Length : Math.Abs(i - j);
    }

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Text(bool value) => value ? "true" : "false";

    private static string Text(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Pets(RoommateProfile p) => $"hasPet={Text(p.HasPet)},acceptsPet={Text(p.AcceptsPet)}";

    private static string Budget(RoommateProfile p) =>
        $"{p.BudgetMin.ToString(CultureInfo.InvariantCulture)}-{p.BudgetMax.ToString(CultureInfo.InvariantCulture)}";
}
