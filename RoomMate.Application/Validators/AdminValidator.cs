using System.Text.RegularExpressions;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.Enums;
using RoomMate.Domain.Exceptions;

namespace RoomMate.Application.Validators;

public record ValidAmenity(string Code, string NameVi, string NameEn, string? Icon, short SortOrder);

public record ValidCampus(
    string SchoolName, string? SchoolShortName, string? SchoolNameEn, string? SchoolLogoUrl,
    string Name, string Address, int WardId, double Latitude, double Longitude);

/// <summary>Kiểm tra dữ liệu Admin gửi lên (duyệt tin, danh mục). Lỗi trả 400 kèm danh sách theo trường.</summary>
public static partial class AdminValidator
{
    public static readonly string[] RejectionReasons =
        [RejectionReason.WrongPhotos, RejectionReason.WrongInformation, RejectionReason.Violation, RejectionReason.Duplicate, RejectionReason.Other];

    /// <summary>BR-18: ít nhất một lý do trong danh sách, ghi chú tối đa 1.000 ký tự.</summary>
    public static (List<string> Reasons, string? Note) ValidateRejection(RejectRoomRequest r)
    {
        var errors = new Dictionary<string, string[]>();
        var reasons = new List<string>();
        foreach (var reason in r.Reasons ?? [])
        {
            var match = RejectionReasons.FirstOrDefault(x => string.Equals(x, reason?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match is null) { errors["reasons"] = [$"Each reason must be one of: {string.Join(", ", RejectionReasons)}."]; break; }
            if (!reasons.Contains(match)) reasons.Add(match);
        }

        if (reasons.Count == 0 && !errors.ContainsKey("reasons")) errors["reasons"] = ["Choose at least one rejection reason."];
        var note = string.IsNullOrWhiteSpace(r.Note) ? null : r.Note.Trim();
        if (note is { Length: > 1000 }) errors["note"] = ["Note must not exceed 1,000 characters."];
        if (r.UpdatedAt is null) errors["updatedAt"] = ["Send the updatedAt value of the version you reviewed."];
        Throw(errors);
        return (reasons, note);
    }

    public static string ValidateReason(string? reason, int max = 500)
    {
        var value = (reason ?? "").Trim();
        if (value.Length == 0 || value.Length > max)
            Throw(new() { ["reason"] = [$"A reason between 1 and {max} characters is required."] });
        return value;
    }

    public static ValidAmenity ValidateAmenity(AmenityRequest r)
    {
        var errors = new Dictionary<string, string[]>();
        var code = (r.Code ?? "").Trim().ToLowerInvariant();
        if (!CodeRegex().IsMatch(code)) errors["code"] = ["Code must be 2-50 characters: lowercase letters, digits and underscores."];
        var nameVi = Collapse(r.NameVi);
        var nameEn = Collapse(r.NameEn);
        if (nameVi.Length is 0 or > 100) errors["nameVi"] = ["Vietnamese name must be between 1 and 100 characters."];
        if (nameEn.Length is 0 or > 100) errors["nameEn"] = ["English name must be between 1 and 100 characters."];
        var icon = string.IsNullOrWhiteSpace(r.Icon) ? null : r.Icon.Trim();
        if (icon is { Length: > 50 }) errors["icon"] = ["Icon must not exceed 50 characters."];
        if (r.SortOrder is < 0 or > 1000) errors["sortOrder"] = ["Sort order must be between 0 and 1000."];
        Throw(errors);
        return new ValidAmenity(code, nameVi, nameEn, icon, r.SortOrder ?? 0);
    }

    public static ValidCampus ValidateCampus(CampusRequest r)
    {
        var errors = new Dictionary<string, string[]>();
        var schoolName = Collapse(r.SchoolName);
        if (schoolName.Length is 0 or > 200) errors["schoolName"] = ["School name must be between 1 and 200 characters."];
        var shortName = Optional(r.SchoolShortName);
        if (shortName is { Length: > 50 }) errors["schoolShortName"] = ["Short name must not exceed 50 characters."];
        var nameEn = Optional(r.SchoolNameEn);
        if (nameEn is { Length: > 200 }) errors["schoolNameEn"] = ["English school name must not exceed 200 characters."];
        var logo = Optional(r.SchoolLogoUrl);
        if (logo is not null && (logo.Length > 500 || !Uri.TryCreate(logo, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps))
            errors["schoolLogoUrl"] = ["Logo must be an https URL of at most 500 characters."];
        var name = Collapse(r.Name);
        if (name.Length is 0 or > 200) errors["name"] = ["Campus name must be between 1 and 200 characters."];
        var address = Collapse(r.Address);
        if (address.Length is 0 or > 300) errors["address"] = ["Address must be between 1 and 300 characters."];
        if (r.WardId is null) errors["wardId"] = ["Ward is required."];
        if (r.Latitude is not { } lat || r.Longitude is not { } lon || lat is < 6 or > 23.5 || lon is < 102 or > 117.5)
            errors["location"] = ["Pin the campus location inside Vietnam."];
        Throw(errors);
        return new ValidCampus(schoolName, shortName, nameEn, logo, name, address, r.WardId!.Value, r.Latitude!.Value, r.Longitude!.Value);
    }

    private static string? Optional(string? value) => string.IsNullOrWhiteSpace(value) ? null : Collapse(value);

    private static string Collapse(string? value) =>
        string.Join(' ', (value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static void Throw(Dictionary<string, string[]> errors)
    {
        if (errors.Count > 0) throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.") { Errors = errors };
    }

    [GeneratedRegex("^[a-z0-9_]{2,50}$")]
    private static partial Regex CodeRegex();
}
