using System.Net.Mail;
using System.Text.RegularExpressions;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.Enums;
using RoomMate.Domain.Exceptions;

namespace RoomMate.Application.Validators;

/// <summary>Dữ liệu đăng ký đã kiểm tra và chuẩn hóa.</summary>
public record ValidRegistration(string Role, string Email, string Password, string FullName, string? Phone, string Language);

/// <summary>Kiểm tra đầu vào của đăng ký và OTP (BR-01, BR-02, BR-05). Lỗi trả 400 kèm danh sách theo trường.</summary>
public static partial class AuthValidator
{
    public const int OtpLength = 6;

    public static ValidRegistration ValidateRegister(RegisterRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        // BR-01: chỉ chọn được Người thuê hoặc Chủ trọ; Admin không đăng ký được.
        string? role = null;
        if (string.Equals(request.Role?.Trim(), UserRole.Tenant, StringComparison.OrdinalIgnoreCase)) role = UserRole.Tenant;
        else if (string.Equals(request.Role?.Trim(), UserRole.Landlord, StringComparison.OrdinalIgnoreCase)) role = UserRole.Landlord;
        else errors["role"] = ["Role must be either 'Tenant' or 'Landlord'."];

        var email = NormalizeEmail(request.Email, errors);

        var password = request.Password ?? "";
        var passwordError = ValidatePassword(password);
        if (passwordError is not null) errors["password"] = [passwordError];

        var fullName = CollapseSpaces(request.FullName);
        if (fullName.Length == 0) errors["fullName"] = ["Full name is required."];
        else if (fullName.Length > 100) errors["fullName"] = ["Full name must not exceed 100 characters."];

        // BR-02: số điện thoại bắt buộc với Chủ trọ, tùy chọn với Người thuê; nếu có thì phải đúng định dạng.
        string? phone = null;
        if (string.IsNullOrWhiteSpace(request.Phone))
        {
            if (role == UserRole.Landlord) errors["phone"] = ["Phone number is required for landlords."];
        }
        else
        {
            phone = NormalizeVietnamesePhone(request.Phone);
            if (phone is null)
                errors["phone"] = ["Phone number must be a valid Vietnamese mobile number (10 digits starting with 03, 05, 07, 08 or 09)."];
        }

        string? language = null;
        if (string.IsNullOrWhiteSpace(request.Language)) language = AppLanguage.En;
        else if (string.Equals(request.Language.Trim(), AppLanguage.En, StringComparison.OrdinalIgnoreCase)) language = AppLanguage.En;
        else if (string.Equals(request.Language.Trim(), AppLanguage.Vi, StringComparison.OrdinalIgnoreCase)) language = AppLanguage.Vi;
        else errors["language"] = ["Language must be either 'En' or 'Vi'."];

        if (!request.AcceptTerms) errors["acceptTerms"] = ["You must accept the Terms of Service and Privacy Policy."];

        ThrowIfAny(errors);
        return new ValidRegistration(role!, email!, password, fullName, phone, language!);
    }

    public static string ValidateEmailOnly(string? email)
    {
        var errors = new Dictionary<string, string[]>();
        var normalized = NormalizeEmail(email, errors);
        ThrowIfAny(errors);
        return normalized!;
    }

    public static (string Email, string Code) ValidateVerify(VerifyOtpRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        var email = NormalizeEmail(request.Email, errors);
        var code = request.Code?.Trim() ?? "";
        if (!OtpRegex().IsMatch(code)) errors["code"] = [$"Verification code must be exactly {OtpLength} digits."];
        ThrowIfAny(errors);
        return (email!, code);
    }

    /// <summary>
    /// Ô Tài khoản (FR-AUTH-02): có ký tự @ thì là email (chữ thường), còn lại chuẩn hóa thành số điện thoại +84.
    /// Trả về (null, null) nếu không phải email hay số điện thoại hợp lệ.
    /// </summary>
    public static (string? Email, string? Phone) ParseAccount(string? account)
    {
        var value = account?.Trim() ?? "";
        if (value.Contains('@'))
            return value.Length <= 254 && EmailRegex().IsMatch(value) ? (value.ToLowerInvariant(), null) : (null, null);
        return (null, NormalizeVietnamesePhone(value));
    }

    /// <summary>Ô Tài khoản bắt buộc và phải là email hoặc số điện thoại hợp lệ (quên mật khẩu).</summary>
    public static (string? Email, string? Phone) ValidateAccount(string? account)
    {
        var parsed = ParseAccount(account);
        if (parsed is (null, null))
            ThrowIfAny(new() { ["account"] = [string.IsNullOrWhiteSpace(account)
                ? "Email or phone number is required."
                : "Enter a valid email address or Vietnamese mobile number."] });
        return parsed;
    }

    public static string ValidateOtpCode(string? code)
    {
        var value = code?.Trim() ?? "";
        if (!OtpRegex().IsMatch(value)) ThrowIfAny(new() { ["code"] = [$"Verification code must be exactly {OtpLength} digits."] });
        return value;
    }

    /// <summary>Mật khẩu mới phải theo BR-05; lỗi trả về theo tên trường <paramref name="field"/>.</summary>
    public static string ValidateNewPassword(string? password, string field)
    {
        var error = ValidatePassword(password ?? "");
        if (error is not null) ThrowIfAny(new() { [field] = [error] });
        return password!;
    }

    /// <summary>BR-05: 8-64 ký tự, có ít nhất một chữ cái, một chữ số và một ký tự đặc biệt.</summary>
    public static string? ValidatePassword(string password)
    {
        if (password.Length is < 8 or > 64) return "Password must be between 8 and 64 characters.";
        if (!password.Any(char.IsLetter)) return "Password must contain at least one letter.";
        if (!password.Any(char.IsDigit)) return "Password must contain at least one digit.";
        if (!password.Any(c => !char.IsLetterOrDigit(c) && !char.IsWhiteSpace(c)))
            return "Password must contain at least one special character.";
        return null;
    }

    /// <summary>
    /// BR-02: di động Việt Nam 10 số đầu 03, 05, 07, 08, 09. Nhận 0xxxxxxxxx, 84xxxxxxxxx, +84xxxxxxxxx
    /// (cho phép khoảng trắng, dấu chấm, gạch ngang) và trả về dạng E.164 +84xxxxxxxxx; sai thì trả null.
    /// </summary>
    public static string? NormalizeVietnamesePhone(string? input)
    {
        if (input is null) return null;
        var digits = PhoneSeparatorRegex().Replace(input.Trim(), "");
        if (digits.StartsWith("+84")) digits = digits[3..];
        else if (digits.StartsWith("84") && digits.Length == 11) digits = digits[2..];
        else if (digits.StartsWith('0')) digits = digits[1..];
        else return null;
        return VietnameseMobileRegex().IsMatch(digits) ? "+84" + digits : null;
    }

    /// <summary>Email chuẩn: đúng cú pháp, có tên miền dạng a.b, tối đa 254 ký tự; trả về dạng chữ thường.</summary>
    private static string? NormalizeEmail(string? input, Dictionary<string, string[]> errors)
    {
        var email = input?.Trim() ?? "";
        if (email.Length == 0)
        {
            errors["email"] = ["Email is required."];
            return null;
        }

        if (email.Length > 254 || !EmailRegex().IsMatch(email) || !MailAddress.TryCreate(email, out var parsed)
            || !string.Equals(parsed.Address, email, StringComparison.Ordinal) || email.Split('@')[0].Length > 64)
        {
            errors["email"] = ["Email address is not valid."];
            return null;
        }

        return email.ToLowerInvariant();
    }

    private static string CollapseSpaces(string? value) =>
        string.Join(' ', (value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static void ThrowIfAny(Dictionary<string, string[]> errors)
    {
        if (errors.Count > 0)
            throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.") { Errors = errors };
    }

    // Phần trước @: chữ, số và . _ % + - (không bắt đầu/kết thúc bằng dấu chấm, không có hai dấu chấm liền);
    // tên miền: các nhãn chữ số và gạch ngang, phần cuối là chữ cái dài từ 2 ký tự.
    [GeneratedRegex(@"^(?!\.)(?!.*\.\.)[A-Za-z0-9._%+\-]+(?<!\.)@(?:[A-Za-z0-9](?:[A-Za-z0-9\-]{0,61}[A-Za-z0-9])?\.)+[A-Za-z]{2,63}$")]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"^(3|5|7|8|9)[0-9]{8}$")]
    private static partial Regex VietnameseMobileRegex();

    [GeneratedRegex(@"[\s.\-()]")]
    private static partial Regex PhoneSeparatorRegex();

    [GeneratedRegex(@"^[0-9]{6}$")]
    private static partial Regex OtpRegex();
}
