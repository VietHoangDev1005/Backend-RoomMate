using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.Exceptions;

namespace RoomMate.Application.Validators;

public record ValidMember(string FullName, string? Phone, string? Email);

public record ValidTenancy(
    DateOnly StartDate, long MonthlyRent, long Deposit, short BillingDay, short PaymentDueDays,
    int? ElectricityReading, int? WaterReading, List<ValidMember> Members);

public record ValidSelfManaged(string DisplayName, string? AddressText, DateOnly StartDate, long MonthlyRent, long Deposit, short BillingDay);

/// <summary>Kiểm tra đầu vào lượt thuê (BR-50 đến BR-54, BR-59). Lỗi trả 400 kèm danh sách theo trường.</summary>
public static class TenancyValidator
{
    public const long MaxMoney = 1_000_000_000;
    public const int MaxReading = 99_999_999;

    /// <summary>Ngày vào lùi tối đa 1 năm (nhập lượt thuê đang có) và tới trước tối đa 60 ngày.</summary>
    public const int MaxPastDays = 366, MaxFutureDays = 60;

    public static ValidTenancy ValidateCreate(CreateTenancyRequest r, long roomRent, long roomDeposit, bool meteredWater, DateOnly today)
    {
        var errors = new Dictionary<string, string[]>();
        var start = StartDate(r.StartDate, today, errors);
        var rent = Money(r.MonthlyRent ?? roomRent, "monthlyRent", errors);
        var deposit = Money(r.Deposit ?? roomDeposit, "deposit", errors);
        var billingDay = BillingDay(r.BillingDay, errors);
        var dueDays = r.PaymentDueDays ?? 5;
        if (dueDays is < 1 or > 15) errors["paymentDueDays"] = ["Payment due days must be between 1 and 15."];

        // BR-54: chỉ số đầu kỳ nhập khi tạo lượt thuê.
        if (r.ElectricityReading is not (>= 0 and <= MaxReading)) errors["electricityReading"] = ["Enter the starting electricity meter reading."];
        if (meteredWater && r.WaterReading is not (>= 0 and <= MaxReading)) errors["waterReading"] = ["Enter the starting water meter reading."];
        else if (!meteredWater && r.WaterReading is not null and not (>= 0 and <= MaxReading)) errors["waterReading"] = ["The water meter reading is invalid."];

        var members = new List<ValidMember>();
        foreach (var (m, i) in (r.Members ?? []).Select((m, i) => (m, i)))
        {
            var name = Name(m.FullName, 100);
            if (name is null) errors[$"members[{i}].fullName"] = ["Full name is required (at most 100 characters)."];
            var phone = Phone(m.Phone, $"members[{i}].phone", errors);
            var email = Email(m.Email, $"members[{i}].email", errors);
            if (name is not null) members.Add(new ValidMember(name, phone, email));
        }

        Throw(errors);
        return new ValidTenancy(start, rent, deposit, billingDay, dueDays, r.ElectricityReading, r.WaterReading, members);
    }

    public static ValidSelfManaged ValidateSelfManaged(CreateSelfManagedTenancyRequest r, DateOnly today)
    {
        var errors = new Dictionary<string, string[]>();
        var name = Name(r.DisplayName, 150);
        if (name is null) errors["displayName"] = ["Room name is required (at most 150 characters)."];
        var address = string.IsNullOrWhiteSpace(r.AddressText) ? null : r.AddressText.Trim();
        if (address is { Length: > 300 }) errors["addressText"] = ["Address must not exceed 300 characters."];
        var start = StartDate(r.StartDate, today, errors);
        if (r.MonthlyRent is null) errors["monthlyRent"] = ["Monthly rent is required."];
        var rent = Money(r.MonthlyRent ?? 0, "monthlyRent", errors);
        var deposit = Money(r.Deposit ?? 0, "deposit", errors);
        var billingDay = BillingDay(r.BillingDay, errors);
        Throw(errors);
        return new ValidSelfManaged(name!, address, start, rent, deposit, billingDay);
    }

    /// <summary>Đúng một trong email hoặc số điện thoại; số điện thoại chuẩn hóa về +84.</summary>
    public static (string? Email, string? Phone) ValidateInvite(InviteTenancyMemberRequest r)
    {
        var errors = new Dictionary<string, string[]>();
        var email = Email(r.Email, "email", errors);
        var phone = Phone(r.Phone, "phone", errors);
        if (errors.Count == 0 && (email is null) == (phone is null)) errors["email"] = ["Enter either an email or a phone number."];
        Throw(errors);
        return (email, phone);
    }

    public static ValidMember ValidateTemporary(AddTemporaryMemberRequest r)
    {
        var errors = new Dictionary<string, string[]>();
        var name = Name(r.FullName, 100);
        if (name is null) errors["fullName"] = ["Full name is required (at most 100 characters)."];
        var phone = Phone(r.Phone, "phone", errors);
        Throw(errors);
        return new ValidMember(name!, phone, null);
    }

    public static string ValidateCode(string? code)
    {
        var value = (code ?? "").Trim().ToUpperInvariant();
        if (value.Length != 6) Throw(new() { ["code"] = ["The invite code has 6 characters."] });
        return value;
    }

    private static DateOnly StartDate(DateOnly? value, DateOnly today, Dictionary<string, string[]> errors)
    {
        if (value is null) errors["startDate"] = ["Start date is required."];
        else if (value < today.AddDays(-MaxPastDays) || value > today.AddDays(MaxFutureDays))
            errors["startDate"] = [$"Start date must be within the last year and at most {MaxFutureDays} days ahead."];
        return value ?? today;
    }

    private static long Money(long value, string field, Dictionary<string, string[]> errors)
    {
        if (value is < 0 or > MaxMoney) errors[field] = ["Amount must be between 0 and 1,000,000,000 VND."];
        return value;
    }

    private static short BillingDay(short? value, Dictionary<string, string[]> errors)
    {
        // BR-53: ngày chốt từ 1 đến 28 để tháng nào cũng có.
        if (value is not (>= 1 and <= 28)) errors["billingDay"] = ["Billing day must be between 1 and 28."];
        return value ?? 1;
    }

    private static string? Name(string? value, int max)
    {
        var name = string.Join(' ', (value ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return name.Length is 0 || name.Length > max ? null : name;
    }

    private static string? Phone(string? value, string field, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var phone = AuthValidator.NormalizeVietnamesePhone(value);
        if (phone is null) errors[field] = ["Phone number must be a valid Vietnamese mobile number."];
        return phone;
    }

    private static string? Email(string? value, string field, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var email = value.Trim().ToLowerInvariant();
        if (email.Length > 254 || !System.Net.Mail.MailAddress.TryCreate(email, out var parsed) || parsed.Address != email)
            errors[field] = ["Email is invalid."];
        return email;
    }

    private static void Throw(Dictionary<string, string[]> errors)
    {
        if (errors.Count > 0) throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.") { Errors = errors };
    }
}
