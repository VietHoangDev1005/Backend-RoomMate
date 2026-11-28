using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.Enums;
using RoomMate.Domain.Exceptions;

namespace RoomMate.Application.Validators;

public record ValidProfile(string FullName, string? Phone, string? AvatarUrl, string? Gender, DateOnly? DateOfBirth, string Language, Guid? CampusId);

public record ValidPayoutAccount(string BankBin, string BankName, string AccountNumber, string AccountName);

/// <summary>Kiểm tra hồ sơ (FR-AUTH-06, BR-02) và tài khoản nhận tiền (FR-AUTH-07). Lỗi trả 400 kèm danh sách theo trường.</summary>
public static partial class UserValidator
{
    public static ValidProfile ValidateProfile(UpdateProfileRequest request, string role, DateOnly today)
    {
        var errors = new Dictionary<string, string[]>();

        var fullName = string.Join(' ', (request.FullName ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (fullName.Length == 0) errors["fullName"] = ["Full name is required."];
        else if (fullName.Length > 100) errors["fullName"] = ["Full name must not exceed 100 characters."];

        // BR-02: số điện thoại bắt buộc với Chủ trọ, tùy chọn với Người thuê.
        string? phone = null;
        if (string.IsNullOrWhiteSpace(request.Phone))
        {
            if (role == UserRole.Landlord) errors["phone"] = ["Phone number is required for landlords."];
        }
        else
        {
            phone = AuthValidator.NormalizeVietnamesePhone(request.Phone);
            if (phone is null)
                errors["phone"] = ["Phone number must be a valid Vietnamese mobile number (10 digits starting with 03, 05, 07, 08 or 09)."];
        }

        string? avatarUrl = null;
        if (!string.IsNullOrWhiteSpace(request.AvatarUrl))
        {
            avatarUrl = request.AvatarUrl.Trim();
            if (avatarUrl.Length > 500 || !Uri.TryCreate(avatarUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
                errors["avatarUrl"] = ["Avatar URL must be a valid https URL of at most 500 characters."];
        }

        string? gender = null;
        if (!string.IsNullOrWhiteSpace(request.Gender))
        {
            gender = new[] { Gender.Male, Gender.Female, Gender.Other }
                .FirstOrDefault(g => string.Equals(g, request.Gender.Trim(), StringComparison.OrdinalIgnoreCase));
            if (gender is null) errors["gender"] = ["Gender must be 'Male', 'Female' or 'Other'."];
        }

        if (request.DateOfBirth is { } dob && (dob > today || dob < new DateOnly(1900, 1, 1)))
            errors["dateOfBirth"] = ["Date of birth must be a past date after 1900-01-01."];

        var language = new[] { AppLanguage.En, AppLanguage.Vi }
            .FirstOrDefault(l => string.Equals(l, request.Language?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (language is null) errors["language"] = ["Language must be either 'En' or 'Vi'."];

        // FR-AUTH-06: chỉ Người thuê có trường và cơ sở đang học.
        if (request.CampusId is not null && role != UserRole.Tenant)
            errors["campusId"] = ["Only tenants can set a school campus."];

        Throw(errors);
        return new ValidProfile(fullName, phone, avatarUrl, gender, request.DateOfBirth, language!, request.CampusId);
    }

    /// <summary>
    /// Mã BIN 6 số theo VietQR; số tài khoản 6-19 chữ số; tên chủ tài khoản chuyển thành chữ in hoa không dấu
    /// như ngân hàng in trên thẻ (VietQR yêu cầu dạng này).
    /// </summary>
    public static ValidPayoutAccount ValidatePayoutAccount(PayoutAccountRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        var bin = request.BankBin?.Trim() ?? "";
        if (!BankBinRegex().IsMatch(bin)) errors["bankBin"] = ["Bank BIN must be exactly 6 digits."];

        var bankName = request.BankName?.Trim() ?? "";
        if (bankName.Length == 0) errors["bankName"] = ["Bank name is required."];
        else if (bankName.Length > 100) errors["bankName"] = ["Bank name must not exceed 100 characters."];

        var accountNumber = Regex.Replace(request.AccountNumber ?? "", @"[\s.\-]", "");
        if (!AccountNumberRegex().IsMatch(accountNumber)) errors["accountNumber"] = ["Account number must contain 6 to 19 digits."];

        var accountName = ToBankName(request.AccountName);
        if (accountName.Length == 0) errors["accountName"] = ["Account holder name is required."];
        else if (accountName.Length > 100 || !AccountNameRegex().IsMatch(accountName))
            errors["accountName"] = ["Account holder name may only contain letters and spaces (at most 100 characters)."];

        Throw(errors);
        return new ValidPayoutAccount(bin, bankName, accountNumber, accountName);
    }

    /// <summary>"Nguyễn Văn Đức" thành "NGUYEN VAN DUC".</summary>
    public static string ToBankName(string? name)
    {
        var decomposed = (name ?? "").Replace('đ', 'd').Replace('Đ', 'D').Normalize(NormalizationForm.FormD);
        var plain = new string(decomposed.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
        return string.Join(' ', plain.ToUpperInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private static void Throw(Dictionary<string, string[]> errors)
    {
        if (errors.Count > 0)
            throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.") { Errors = errors };
    }

    [GeneratedRegex(@"^[0-9]{6}$")]
    private static partial Regex BankBinRegex();

    [GeneratedRegex(@"^[0-9]{6,19}$")]
    private static partial Regex AccountNumberRegex();

    [GeneratedRegex(@"^[A-Z ]+$")]
    private static partial Regex AccountNameRegex();
}
