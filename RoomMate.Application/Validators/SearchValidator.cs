using System.Text.RegularExpressions;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.Enums;
using RoomMate.Domain.Exceptions;

namespace RoomMate.Application.Validators;

public static partial class SearchValidator
{
    public static readonly string[] Sorts = ["newest", "price_asc", "price_desc", "rating", "nearest"];

    /// <summary>FR-SRCH-03.</summary>
    public static readonly int[] RadiiKm = [1, 2, 3, 5, 10];

    public static readonly int[] TravelMinutes = [10, 15, 20, 30];

    public static readonly string[] TravelModes = ["walk", "bike", "motorbike"];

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

        // FR-SRCH-03, BR-21: bán kính, thời gian đi và "gần trường nhất" đều cần chọn một cơ sở trường.
        if (r.CampusId is null && (r.RadiusKm is not null || r.MaxMinutes is not null || sort == "nearest"))
            errors["campusId"] = ["Choose a campus to filter by distance or travel time, or to sort by nearest."];
        if (r.RadiusKm is { } km && !RadiiKm.Contains(km)) errors["radiusKm"] = [$"Radius must be one of: {string.Join(", ", RadiiKm)} km."];
        if (r.RadiusKm is not null && r.MaxMinutes is not null) errors["maxMinutes"] = ["Filter by either radius or travel time, not both."];
        string? mode = null;
        if (r.MaxMinutes is { } minutes)
        {
            if (!TravelMinutes.Contains(minutes)) errors["maxMinutes"] = [$"Travel time must be one of: {string.Join(", ", TravelMinutes)} minutes."];
            mode = TravelModes.FirstOrDefault(m => string.Equals(m, r.TravelMode?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (mode is null) errors["travelMode"] = [$"Travel mode must be one of: {string.Join(", ", TravelModes)}."];
        }

        BoundingBox? bounds = null;
        var sides = new[] { r.North, r.South, r.East, r.West };
        if (sides.Any(s => s is not null))
        {
            if (sides.Any(s => s is null) || r.South >= r.North || r.West >= r.East
                || r.South < -90 || r.North > 90 || r.West < -180 || r.East > 180)
                errors["bounds"] = ["Send north, south, east and west of the map area, with south < north and west < east."];
            else bounds = new BoundingBox(r.South!.Value, r.West!.Value, r.North!.Value, r.East!.Value);
        }

        if (errors.Count > 0) throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.") { Errors = errors };
        return new RoomSearchFilter(ToTsQuery(r.Q), string.IsNullOrWhiteSpace(r.ProvinceCode) ? null : r.ProvinceCode.Trim(), r.WardId,
            r.MinRent, r.MaxRent, r.MinArea, r.MaxArea, roomTypes, amenities, r.Occupants, gender,
            r.NoCurfew == true, r.NotSharedWithLandlord == true, r.AllowPets == true, sort, now,
            r.CampusId, r.RadiusKm * 1000, mode, r.MaxMinutes * 60, bounds);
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
