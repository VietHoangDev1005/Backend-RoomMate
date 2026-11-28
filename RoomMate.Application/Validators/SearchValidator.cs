using System.Text.RegularExpressions;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.Enums;
using RoomMate.Domain.Exceptions;

namespace RoomMate.Application.Validators;

public static partial class SearchValidator
{
    public static readonly string[] Sorts = ["newest", "price_asc", "price_desc", "rating"];

    public const int MaxKeywords = 10;

    public static RoomSearchFilter Validate(RoomSearchRequest r, DateTime now)
    {
        var errors = new Dictionary<string, string[]>();
        if (r.Q is { Length: > 200 }) errors["q"] = ["Search text must not exceed 200 characters."];
        if (r.ProvinceCode is { Length: > 10 }) errors["provinceCode"] = ["Unknown province code."];
        if (r.MinRent < 0 || r.MaxRent < 0 || r.MinRent > r.MaxRent) errors["rent"] = ["Rent range must be non-negative and min must not exceed max."];
        if (r.MinArea < 0 || r.MaxArea < 0 || r.MinArea > r.MaxArea) errors["area"] = ["Area range must be non-negative and min must not exceed max."];
        if (r.Occupants is not null and not (>= 1 and <= 10)) errors["occupants"] = ["Occupants must be between 1 and 10."];
        if (r.Page is < 1 or > 1000) errors["page"] = ["Page must be between 1 and 1000."];

        var roomTypes = new List<string>();
        foreach (var t in r.RoomTypes ?? [])
        {
            var match = new[] { RoomType.BoardingRoom, RoomType.MiniApartment, RoomType.Dormitory, RoomType.WholeHouse }
                .FirstOrDefault(x => string.Equals(x, t?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match is null) { errors["roomTypes"] = ["Room type must be BoardingRoom, MiniApartment, Dormitory or WholeHouse."]; break; }
            if (!roomTypes.Contains(match)) roomTypes.Add(match);
        }

        var amenities = (r.AmenityIds ?? []).Distinct().ToList();
        if (amenities.Count > 20) errors["amenityIds"] = ["Choose at most 20 amenities."];

        string? gender = null;
        if (!string.IsNullOrWhiteSpace(r.Gender))
        {
            gender = new[] { Gender.Male, Gender.Female }.FirstOrDefault(x => string.Equals(x, r.Gender.Trim(), StringComparison.OrdinalIgnoreCase));
            if (gender is null) errors["gender"] = ["Gender must be Male or Female."];
        }

        var sort = string.IsNullOrWhiteSpace(r.Sort) ? "newest" : r.Sort.Trim().ToLowerInvariant();
        if (!Sorts.Contains(sort)) errors["sort"] = [$"Sort must be one of: {string.Join(", ", Sorts)}."];

        if (errors.Count > 0) throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.") { Errors = errors };
        return new RoomSearchFilter(ToTsQuery(r.Q), string.IsNullOrWhiteSpace(r.ProvinceCode) ? null : r.ProvinceCode.Trim(), r.WardId,
            r.MinRent, r.MaxRent, r.MinArea, r.MaxArea, roomTypes, amenities, r.Occupants, gender,
            r.NoCurfew == true, r.NotSharedWithLandlord == true, r.AllowPets == true, sort, now);
    }

    /// <summary>
    /// Câu tìm kiếm thành tsquery: mỗi từ (chữ hoặc số) khớp tiền tố, mọi từ đều phải có ("phong:* &amp; tro:*").
    /// Bỏ mọi ký tự khác nên người dùng không chèn được cú pháp tsquery. Null nếu không còn từ nào.
    /// </summary>
    public static string? ToTsQuery(string? query)
    {
        var words = WordRegex().Matches((query ?? "").ToLowerInvariant())
            .Select(m => m.Value.Length > 40 ? m.Value[..40] : m.Value)
            .Distinct()
            .Take(MaxKeywords)
            .ToList();
        return words.Count == 0 ? null : string.Join(" & ", words.Select(w => w + ":*"));
    }

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex WordRegex();
}
