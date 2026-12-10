using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.Enums;
using RoomMate.Domain.Exceptions;

namespace RoomMate.Application.Validators;

/// <summary>Hồ sơ ở ghép đã kiểm tra định dạng; tồn tại của trường, xã/phường, phòng, lượt thuê do service kiểm tra tiếp.</summary>
public record RoommateProfileInput(
    Guid? CampusId,
    List<int> WardIds,
    long BudgetMin,
    long BudgetMax,
    DateOnly MoveInDate,
    string PreferredGender,
    string SleepSchedule,
    short Cleanliness,
    short NoiseTolerance,
    bool Smokes,
    bool HasPet,
    bool AcceptsPet,
    string GuestFrequency,
    string? Bio,
    Guid? RoomId,
    Guid? TenancyId);

/// <summary>FR-RM-01, FR-RM-05, FR-RM-06, BR-40.</summary>
public static class RoommateValidator
{
    public const long MinBudget = 500_000;
    public const long MaxBudget = 20_000_000;
    public const int MaxWards = 5;
    public const int MaxBio = 1000;
    public const int MaxInvitationMessage = 500;

    public static readonly string[] PreferredGenders = [PreferredGender.Any, PreferredGender.Male, PreferredGender.Female];
    public static readonly string[] SleepSchedules = [SleepSchedule.Early, SleepSchedule.Normal, SleepSchedule.Late];
    public static readonly string[] GuestFrequencies = [GuestFrequency.Rarely, GuestFrequency.Sometimes, GuestFrequency.Often];

    /// <param name="today">Hôm nay theo giờ Việt Nam: ngày dọn vào không được trước ngày này.</param>
    public static RoommateProfileInput ValidateProfile(RoommateProfileRequest r, DateOnly today)
    {
        var errors = new Dictionary<string, string[]>();

        var wards = r.PreferredWardIds ?? [];
        if (wards.Count > MaxWards) errors["preferredWardIds"] = [$"Choose at most {MaxWards} wards."];
        else if (wards.Distinct().Count() != wards.Count) errors["preferredWardIds"] = ["Each ward can be chosen only once."];
        // Không có cả hai thì lọc cứng (c) của BR-42 không bao giờ thỏa.
        else if (r.CampusId is null && wards.Count == 0) errors["preferredWardIds"] = ["Choose a campus or at least one ward."];

        if (r.BudgetMin is not { } min || min is < MinBudget or > MaxBudget)
            errors["budgetMin"] = ["Minimum budget must be between 500,000 and 20,000,000 VND."];
        if (r.BudgetMax is not { } max || max is < MinBudget or > MaxBudget)
            errors["budgetMax"] = ["Maximum budget must be between 500,000 and 20,000,000 VND."];
        else if (r.BudgetMin is { } lo && lo > max) errors["budgetMax"] = ["Maximum budget must not be less than the minimum budget."];

        if (r.MoveInDate is not { } moveIn) errors["moveInDate"] = ["Move-in date is required."];
        else if (moveIn < today) errors["moveInDate"] = ["Move-in date cannot be in the past."];

        var preferredGender = Pick(PreferredGenders, r.PreferredGender, "preferredGender", "Preferred gender", errors);
        var sleep = Pick(SleepSchedules, r.SleepSchedule, "sleepSchedule", "Sleep schedule", errors);
        var guests = Pick(GuestFrequencies, r.GuestFrequency, "guestFrequency", "Guest frequency", errors);

        if (r.Cleanliness is not (>= 1 and <= 5)) errors["cleanliness"] = ["Cleanliness must be between 1 and 5."];
        if (r.NoiseTolerance is not (>= 1 and <= 5)) errors["noiseTolerance"] = ["Noise tolerance must be between 1 and 5."];
        if (r.Smokes is null) errors["smokes"] = ["Say whether you smoke."];
        if (r.HasPet is null) errors["hasPet"] = ["Say whether you have a pet."];
        if (r.AcceptsPet is null) errors["acceptsPet"] = ["Say whether you accept pets."];

        var bio = string.IsNullOrWhiteSpace(r.Bio) ? null : r.Bio.Trim();
        if (bio is { Length: > MaxBio }) errors["bio"] = ["Bio must not exceed 1,000 characters."];
        else if (bio is not null && ListingValidator.ContainsContactInfo(bio)) errors["bio"] = [ContactInfoNotAllowed];

        // FR-RM-06: gắn tối đa một trong hai.
        if (r.RoomId is not null && r.TenancyId is not null) errors["roomId"] = ["Attach either a listed room or your tenancy, not both."];

        if (errors.Count > 0) throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.") { Errors = errors };
        return new RoommateProfileInput(
            r.CampusId, wards, r.BudgetMin!.Value, r.BudgetMax!.Value, r.MoveInDate!.Value, preferredGender!, sleep!,
            (short)r.Cleanliness!.Value, (short)r.NoiseTolerance!.Value, r.Smokes!.Value, r.HasPet!.Value, r.AcceptsPet!.Value, guests!,
            bio, r.RoomId, r.TenancyId);
    }

    /// <summary>
    /// BR-41, BR-44: giới thiệu và lời nhắn kèm lời mời hiện cho người khác trước khi lời mời được chấp nhận, nên không được
    /// có số điện thoại, email hay đường link; không thì liên lạc riêng được mà không cần chấp nhận (hồ sơ hứa không lộ liên lạc).
    /// </summary>
    public const string ContactInfoNotAllowed =
        "Remove phone numbers, emails and links. You can chat in the app once a roommate invitation is accepted.";

    /// <summary>Lời nhắn kèm lời mời: tùy chọn, đã trim, tối đa 500 ký tự, không có số điện thoại, email hay link.</summary>
    public static string? ValidateInvitationMessage(string? message)
    {
        var text = string.IsNullOrWhiteSpace(message) ? null : message.Trim();
        var error = text switch
        {
            { Length: > MaxInvitationMessage } => $"Message must not exceed {MaxInvitationMessage} characters.",
            not null when ListingValidator.ContainsContactInfo(text) => ContactInfoNotAllowed,
            _ => null,
        };
        if (error is not null)
            throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.")
            { Errors = new Dictionary<string, string[]> { ["message"] = [error] } };
        return text;
    }

    /// <summary>Bộ lọc thêm của gợi ý: ngân sách không âm, min ≤ max khi có cả hai.</summary>
    public static void ValidateSuggestionQuery(RoommateSuggestionQuery q)
    {
        var errors = new Dictionary<string, string[]>();
        if (q.BudgetMin is < 0) errors["budgetMin"] = ["Minimum budget must not be negative."];
        if (q.BudgetMax is < 0) errors["budgetMax"] = ["Maximum budget must not be negative."];
        else if (q.BudgetMin is { } min && q.BudgetMax is { } max && min > max)
            errors["budgetMax"] = ["Maximum budget must not be less than the minimum budget."];
        if (errors.Count > 0) throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.") { Errors = errors };
    }

    private static string? Pick(string[] allowed, string? value, string field, string label, Dictionary<string, string[]> errors)
    {
        var match = allowed.FirstOrDefault(a => string.Equals(a, value?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (match is null) errors[field] = [$"{label} must be one of: {string.Join(", ", allowed)}."];
        return match;
    }
}
