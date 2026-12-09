using RoomMate.Application.Services;
using RoomMate.Domain.Entities;
using RoomMate.Domain.Enums;

namespace RoomMate.Tests;

/// <summary>BR-42 (lọc cứng) và BR-43 (điểm hợp nhau, bảng 12.5a): hàm thuần, không cần database.</summary>
public sealed class RoommateScorerTests
{
    private static readonly Guid CampusA = Guid.NewGuid(), CampusB = Guid.NewGuid();

    /// <summary>Hồ sơ mẫu; hai hồ sơ mẫu giống hệt nhau thì hợp nhau tuyệt đối.</summary>
    private static RoommateProfile P(Action<RoommateProfile>? edit = null, string? gender = Gender.Male)
    {
        var p = new RoommateProfile
        {
            UserId = Guid.NewGuid(), User = new User { Gender = gender }, IsActive = true, ProvinceCode = "79", CampusId = CampusA,
            PreferredWardIds = [1, 2], BudgetMin = 2_000_000, BudgetMax = 3_000_000, MoveInDate = new DateOnly(2027, 1, 1),
            PreferredGender = PreferredGender.Any, SleepSchedule = SleepSchedule.Normal, Cleanliness = 3, NoiseTolerance = 3,
            Smokes = false, HasPet = false, AcceptsPet = true, GuestFrequency = GuestFrequency.Sometimes,
        };
        edit?.Invoke(p);
        return p;
    }

    private static decimal Points(RoommateProfile a, RoommateProfile b, string criterion) =>
        RoommateScorer.Score(a, b).Items.Single(i => i.Criterion == criterion).Points;

    // ----- Điểm (BR-43) -----

    [Fact]
    public void Identical_profiles_score_100_with_eight_full_lines_in_table_order()
    {
        var score = RoommateScorer.Score(P(), P());
        Assert.Equal(100, score.Total);
        Assert.Equal(
            ["SleepSchedule", "Cleanliness", "Smoking", "Pets", "NoiseTolerance", "GuestFrequency", "Budget", "MoveInDate"],
            score.Items.Select(i => i.Criterion));
        Assert.Equal([20, 20, 15, 10, 10, 10, 10, 5], score.Items.Select(i => i.MaxPoints));
        Assert.All(score.Items, i => Assert.True(i.IsSame));
    }

    [Theory]
    [InlineData("Normal", "Normal", 20)]
    [InlineData("Early", "Normal", 10)]
    [InlineData("Late", "Normal", 10)]
    [InlineData("Early", "Late", 0)]
    public void Sleep_schedule_gives_20_10_0_for_0_1_2_steps(string a, string b, int expected) =>
        Assert.Equal(expected, Points(P(p => p.SleepSchedule = a), P(p => p.SleepSchedule = b), RoommateScorer.SleepScheduleCriterion));

    [Theory]
    [InlineData(3, 3, 20)]
    [InlineData(2, 5, 5)]
    [InlineData(1, 5, 0)]
    [InlineData(5, 1, 0)]
    public void Cleanliness_loses_5_per_step_and_never_goes_negative(int a, int b, int expected)
    {
        var points = Points(P(p => p.Cleanliness = (short)a), P(p => p.Cleanliness = (short)b), RoommateScorer.CleanlinessCriterion);
        Assert.Equal(expected, points);
        Assert.True(points >= 0);
    }

    [Theory]
    [InlineData(3, 3, "10")]
    [InlineData(3, 4, "7.5")]
    [InlineData(2, 5, "2.5")]
    [InlineData(1, 5, "0")]
    public void Noise_tolerance_loses_2_5_per_step(int a, int b, string expected) =>
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture),
            Points(P(p => p.NoiseTolerance = (short)a), P(p => p.NoiseTolerance = (short)b), RoommateScorer.NoiseToleranceCriterion));

    [Fact]
    public void Smoking_scores_15_only_when_both_answer_the_same()
    {
        Assert.Equal(15, Points(P(p => p.Smokes = true), P(p => p.Smokes = true), RoommateScorer.SmokingCriterion));
        Assert.Equal(0, Points(P(p => p.Smokes = true), P(p => p.Smokes = false), RoommateScorer.SmokingCriterion));
    }

    [Fact]
    public void Pets_score_0_when_either_side_has_a_pet_the_other_does_not_accept()
    {
        var hasPet = P(p => { p.HasPet = true; p.AcceptsPet = true; });
        var refuses = P(p => { p.HasPet = false; p.AcceptsPet = false; });
        var accepts = P(p => { p.HasPet = false; p.AcceptsPet = true; });

        Assert.Equal(0, Points(hasPet, refuses, RoommateScorer.PetsCriterion));
        Assert.Equal(0, Points(refuses, hasPet, RoommateScorer.PetsCriterion));
        Assert.Equal(10, Points(hasPet, accepts, RoommateScorer.PetsCriterion));
        Assert.Equal(10, Points(hasPet, P(p => { p.HasPet = true; p.AcceptsPet = true; }), RoommateScorer.PetsCriterion));
        // Không ai có thú cưng: không ai bị làm phiền, kể cả khi cả hai không chấp nhận.
        Assert.Equal(10, Points(refuses, P(p => { p.HasPet = false; p.AcceptsPet = false; }), RoommateScorer.PetsCriterion));
    }

    [Theory]
    [InlineData("Rarely", "Rarely", 10)]
    [InlineData("Rarely", "Sometimes", 5)]
    [InlineData("Often", "Sometimes", 5)]
    [InlineData("Rarely", "Often", 0)]
    public void Guest_frequency_gives_10_5_0(string a, string b, int expected) =>
        Assert.Equal(expected, Points(P(p => p.GuestFrequency = a), P(p => p.GuestFrequency = b), RoommateScorer.GuestFrequencyCriterion));

    [Theory]
    // Khoảng lồng nhau: phần giao = cả khoảng hẹp hơn.
    [InlineData(1_000_000, 5_000_000, 2_000_000, 3_000_000, "10")]
    // Giao một nửa khoảng hẹp hơn (cùng độ dài 2 triệu, giao 1 triệu).
    [InlineData(2_000_000, 4_000_000, 3_000_000, 5_000_000, "5")]
    // Khoảng hẹp hơn dài 0 (min = max) nằm trong khoảng kia.
    [InlineData(2_000_000, 4_000_000, 3_000_000, 3_000_000, "10")]
    // Chỉ chạm ở biên: qua lọc cứng nhưng phần giao dài 0.
    [InlineData(2_000_000, 3_000_000, 3_000_000, 4_000_000, "0")]
    // Rời nhau (trang chi tiết không bắt buộc qua lọc cứng): 0, không âm.
    [InlineData(2_000_000, 3_000_000, 5_000_000, 6_000_000, "0")]
    public void Budget_scores_the_overlap_over_the_narrower_range(long aMin, long aMax, long bMin, long bMax, string expected)
    {
        var a = P(p => { p.BudgetMin = aMin; p.BudgetMax = aMax; });
        var b = P(p => { p.BudgetMin = bMin; p.BudgetMax = bMax; });
        var points = decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(points, Points(a, b, RoommateScorer.BudgetCriterion));
        Assert.Equal(points, Points(b, a, RoommateScorer.BudgetCriterion));
    }

    [Theory]
    [InlineData(14, 5)]
    [InlineData(15, 2)]
    [InlineData(30, 2)]
    [InlineData(31, 0)]
    public void Move_in_date_gives_5_within_14_days_2_within_30_days(int days, int expected)
    {
        var a = P();
        var b = P(p => p.MoveInDate = a.MoveInDate.AddDays(days));
        Assert.Equal(expected, Points(a, b, RoommateScorer.MoveInDateCriterion));
        Assert.Equal(expected, Points(b, a, RoommateScorer.MoveInDateCriterion));
    }

    [Fact]
    public void Total_rounds_half_points_away_from_zero()
    {
        // 20 + 20 + 15 + 10 + 7,5 + 10 + 10 + 5 = 97,5 → 98.
        var noise = RoommateScorer.Score(P(p => p.NoiseTolerance = 3), P(p => p.NoiseTolerance = 4));
        Assert.Equal(98, noise.Total);
        Assert.False(noise.Items.Single(i => i.Criterion == RoommateScorer.NoiseToleranceCriterion).IsSame);

        // Chịu ồn lệch 3 (2,5) và mức sạch sẽ lệch 1 (15): 92,5 - 5 = 87,5 → 88.
        Assert.Equal(88, RoommateScorer.Score(P(p => { p.NoiseTolerance = 2; p.Cleanliness = 3; }),
            P(p => { p.NoiseTolerance = 5; p.Cleanliness = 4; })).Total);

        // Ngân sách giao 700.000 / 2.000.000 → 3,5 điểm (tính decimal, không lệch số): 93,5 → 94.
        Assert.Equal(94, RoommateScorer.Score(P(p => { p.BudgetMin = 2_000_000; p.BudgetMax = 4_000_000; }),
            P(p => { p.BudgetMin = 3_300_000; p.BudgetMax = 5_300_000; })).Total);
    }

    [Fact]
    public void Score_is_symmetric_and_reports_both_values()
    {
        var a = P(p => { p.SleepSchedule = SleepSchedule.Early; p.Cleanliness = 5; p.Smokes = true; p.HasPet = true; p.GuestFrequency = GuestFrequency.Often; });
        var b = P(p => { p.SleepSchedule = SleepSchedule.Late; p.Cleanliness = 2; p.AcceptsPet = false; p.BudgetMin = 2_500_000; p.BudgetMax = 6_000_000; });
        var ab = RoommateScorer.Score(a, b);
        var ba = RoommateScorer.Score(b, a);
        Assert.Equal(ab.Total, ba.Total);
        // Giờ ngủ 0 + sạch sẽ 5 + hút thuốc 0 + thú cưng 0 + chịu ồn 10 + dẫn bạn 5 + ngân sách 10 × 500.000 / 1.000.000 + dọn vào 5 = 30.
        Assert.Equal(30, ab.Total);

        var sleep = ab.Items.Single(i => i.Criterion == RoommateScorer.SleepScheduleCriterion);
        Assert.Equal(("Early", "Late"), (sleep.MyValue, sleep.TheirValue));
        var budget = ab.Items.Single(i => i.Criterion == RoommateScorer.BudgetCriterion);
        Assert.Equal(("2000000-3000000", "2500000-6000000"), (budget.MyValue, budget.TheirValue));
    }

    // ----- Lọc cứng (BR-42) -----

    [Fact]
    public void Gender_must_fit_both_preferences()
    {
        var male = P(gender: Gender.Male);
        var female = P(gender: Gender.Female);
        Assert.True(RoommateScorer.IsMatch(male, female));

        // A muốn ở với nữ, B là nam: không hợp dù B chấp nhận mọi giới tính.
        Assert.False(RoommateScorer.IsMatch(P(p => p.PreferredGender = PreferredGender.Female, Gender.Male), P(gender: Gender.Male)));
        Assert.False(RoommateScorer.IsMatch(P(gender: Gender.Male), P(p => p.PreferredGender = PreferredGender.Female, Gender.Male)));
        Assert.True(RoommateScorer.IsMatch(P(p => p.PreferredGender = PreferredGender.Male, Gender.Male),
            P(p => p.PreferredGender = PreferredGender.Male, Gender.Male)));

        // Giới tính Other chỉ hợp "Any".
        var other = P(gender: Gender.Other);
        Assert.True(RoommateScorer.IsMatch(other, P()));
        Assert.False(RoommateScorer.IsMatch(other, P(p => p.PreferredGender = PreferredGender.Male)));
        Assert.False(RoommateScorer.IsMatch(P(p => p.PreferredGender = PreferredGender.Female), other));
        Assert.True(RoommateScorer.GenderFits(Gender.Other, PreferredGender.Any));
        Assert.False(RoommateScorer.GenderFits(null, PreferredGender.Female));
    }

    [Fact]
    public void Budgets_must_overlap_and_touching_ends_count()
    {
        var a = P(p => { p.BudgetMin = 2_000_000; p.BudgetMax = 3_000_000; });
        Assert.True(RoommateScorer.IsMatch(a, P(p => { p.BudgetMin = 3_000_000; p.BudgetMax = 4_000_000; })));
        Assert.True(RoommateScorer.IsMatch(a, P(p => { p.BudgetMin = 1_000_000; p.BudgetMax = 2_000_000; })));
        Assert.False(RoommateScorer.IsMatch(a, P(p => { p.BudgetMin = 3_000_001; p.BudgetMax = 4_000_000; })));
        Assert.False(RoommateScorer.IsMatch(a, P(p => { p.BudgetMin = 500_000; p.BudgetMax = 1_999_999; })));
    }

    [Fact]
    public void Area_needs_the_same_province_and_the_same_campus_or_a_shared_ward()
    {
        var a = P(p => { p.CampusId = CampusA; p.PreferredWardIds = [1, 2]; });
        // Khác tỉnh: không hợp dù cùng trường.
        Assert.False(RoommateScorer.IsMatch(a, P(p => p.ProvinceCode = "01")));
        // Cùng trường, không chung xã/phường.
        Assert.True(RoommateScorer.IsMatch(a, P(p => { p.CampusId = CampusA; p.PreferredWardIds = [7]; })));
        // Khác trường (hoặc không chọn trường) nhưng chung một xã/phường.
        Assert.True(RoommateScorer.IsMatch(a, P(p => { p.CampusId = CampusB; p.PreferredWardIds = [2, 9]; })));
        Assert.True(RoommateScorer.IsMatch(a, P(p => { p.CampusId = null; p.PreferredWardIds = [1]; })));
        // Khác trường, không chung xã/phường.
        Assert.False(RoommateScorer.IsMatch(a, P(p => { p.CampusId = CampusB; p.PreferredWardIds = [7, 8]; })));
        // Cả hai không chọn trường: null không tính là "cùng trường".
        Assert.False(RoommateScorer.IsMatch(P(p => { p.CampusId = null; p.PreferredWardIds = [1]; }),
            P(p => { p.CampusId = null; p.PreferredWardIds = [3]; })));
    }
}
