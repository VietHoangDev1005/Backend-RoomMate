using System.Globalization;
using System.Text.RegularExpressions;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.Enums;
using RoomMate.Domain.Exceptions;

namespace RoomMate.Application.Validators;

public record ValidProperty(
    string Name, string AddressLine, int WardId, double Latitude, double Longitude,
    long ElectricityPrice, long WaterPrice, string WaterBillingType,
    long InternetFee, string InternetBillingType, long TrashFee, string TrashBillingType,
    long ParkingFee, string ParkingBillingType, TimeOnly? CurfewTime, bool SharedWithLandlord, bool AllowPets);

public record ValidRoomImage(string PublicId, string Url);

public record ValidRoom(
    string Title, string? RoomCode, string RoomType, decimal AreaM2, short? Floor, short MaxOccupants, string GenderRestriction,
    long MonthlyRent, long Deposit, string Description, List<ValidRoomImage> Images, List<int> AmenityIds,
    string Status, DateOnly? AvailableFrom);

/// <summary>Kiểm tra dãy trọ và phòng (BR-12, BR-13, BR-14, BR-16). Lỗi trả 400 kèm danh sách theo trường.</summary>
public static partial class ListingValidator
{
    /// <summary>BR-14: phòng Sắp trống phải có ngày trống trong 60 ngày tới.</summary>
    public const int MaxAvailableSoonDays = 60;

    public static ValidProperty ValidateProperty(PropertyRequest r)
    {
        var errors = new Dictionary<string, string[]>();

        var name = Collapse(r.Name);
        if (name.Length == 0) errors["name"] = ["Property name is required."];
        else if (name.Length > 150) errors["name"] = ["Property name must not exceed 150 characters."];

        // BR-13: địa chỉ gồm tỉnh, xã/phường, số nhà và đường; vị trí ghim trong lãnh thổ Việt Nam.
        var address = Collapse(r.AddressLine);
        if (address.Length == 0) errors["addressLine"] = ["House number and street are required."];
        else if (address.Length > 255) errors["addressLine"] = ["Address must not exceed 255 characters."];
        if (r.WardId is null) errors["wardId"] = ["Ward is required."];
        if (r.Latitude is not { } lat || r.Longitude is not { } lon || lat is < 6 or > 23.5 || lon is < 102 or > 117.5)
            errors["location"] = ["Pin the property location inside Vietnam."];

        // BR-16: giá điện 0 - 10.000 đ/kWh; giá nước và phí dịch vụ không âm.
        if (r.ElectricityPrice is not (>= 0 and <= 10_000)) errors["electricityPrice"] = ["Electricity price must be between 0 and 10,000 VND per kWh."];
        Fee(r.WaterPrice, "waterPrice", "Water price");
        Fee(r.InternetFee, "internetFee", "Internet fee");
        Fee(r.TrashFee, "trashFee", "Trash fee");
        Fee(r.ParkingFee, "parkingFee", "Parking fee");
        var water = OneOf(r.WaterBillingType, "waterBillingType", WaterBillingType.PerCubicMeter, WaterBillingType.PerPerson, WaterBillingType.FixedPerRoom);
        var internet = OneOf(r.InternetBillingType, "internetBillingType", FeeBillingType.PerRoom, FeeBillingType.PerPerson);
        var trash = OneOf(r.TrashBillingType, "trashBillingType", FeeBillingType.PerRoom, FeeBillingType.PerPerson);
        var parking = OneOf(r.ParkingBillingType, "parkingBillingType", FeeBillingType.PerRoom, FeeBillingType.PerPerson);

        TimeOnly? curfew = null;
        if (!string.IsNullOrWhiteSpace(r.CurfewTime))
        {
            if (TimeOnly.TryParseExact(r.CurfewTime.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) curfew = t;
            else errors["curfewTime"] = ["Curfew time must use the 24-hour HH:mm format, for example 23:00."];
        }

        Throw(errors);
        return new ValidProperty(name, address, r.WardId!.Value, r.Latitude!.Value, r.Longitude!.Value,
            r.ElectricityPrice!.Value, r.WaterPrice!.Value, water!, r.InternetFee!.Value, internet!, r.TrashFee!.Value, trash!,
            r.ParkingFee!.Value, parking!, curfew, r.SharedWithLandlord, r.AllowPets);

        void Fee(long? value, string field, string label)
        {
            if (value is not (>= 0 and <= 50_000_000)) errors[field] = [$"{label} must be between 0 and 50,000,000 VND."];
        }

        string? OneOf(string? value, string field, params string[] allowed)
        {
            var match = allowed.FirstOrDefault(a => string.Equals(a, value?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match is null) errors[field] = [$"Must be one of: {string.Join(", ", allowed)}."];
            return match;
        }
    }

    /// <param name="forCreate">Khi tạo phòng mới kiểm tra cả trạng thái ban đầu (Available hoặc AvailableSoon).</param>
    public static ValidRoom ValidateRoom(RoomRequest r, DateOnly today, bool forCreate)
    {
        var errors = new Dictionary<string, string[]>();

        // BR-12
        var title = Collapse(r.Title);
        if (title.Length is < 20 or > 100) errors["title"] = ["Title must be between 20 and 100 characters."];

        var roomCode = string.IsNullOrWhiteSpace(r.RoomCode) ? null : r.RoomCode.Trim();
        if (roomCode is { Length: > 20 }) errors["roomCode"] = ["Room code must not exceed 20 characters."];

        var roomType = Pick(r.RoomType, "roomType", RoomType.BoardingRoom, RoomType.MiniApartment, RoomType.Dormitory, RoomType.WholeHouse);
        var gender = Pick(r.GenderRestriction, "genderRestriction", GenderRestriction.Any, GenderRestriction.Male, GenderRestriction.Female);

        if (r.AreaM2 is not (>= 5 and <= 200) || decimal.Round(r.AreaM2.Value, 1) != r.AreaM2.Value)
            errors["areaM2"] = ["Area must be between 5 and 200 m² with at most one decimal place."];
        if (r.Floor is < -5 or > 100) errors["floor"] = ["Floor must be between -5 and 100."];
        if (r.MaxOccupants is not (>= 1 and <= 10)) errors["maxOccupants"] = ["Maximum occupants must be between 1 and 10."];
        if (r.MonthlyRent is not (>= 300_000 and <= 50_000_000)) errors["monthlyRent"] = ["Monthly rent must be between 300,000 and 50,000,000 VND."];
        if (r.Deposit is null || r.Deposit < 0 || (r.MonthlyRent is { } rent && r.Deposit > rent * 3))
            errors["deposit"] = ["Deposit must be between 0 and 3 times the monthly rent."];

        // BR-12: mô tả 50 - 3.000 ký tự, không chứa số điện thoại hay đường link (liên hệ phải qua nút Hiện số và chat).
        var description = (r.Description ?? "").Trim();
        if (description.Length is < 50 or > 3000) errors["description"] = ["Description must be between 50 and 3,000 characters."];
        else if (PhoneInTextRegex().IsMatch(description)) errors["description"] = ["Description must not contain phone numbers. Buyers contact you through the app."];
        else if (LinkRegex().IsMatch(description)) errors["description"] = ["Description must not contain links."];

        // BR-12: 3 - 15 ảnh JPG/PNG/WEBP; ảnh đầu tiên là ảnh bìa.
        var images = new List<ValidRoomImage>();
        if (r.Images is not { Count: >= 3 and <= 15 }) errors["images"] = ["A listing needs between 3 and 15 photos."];
        else
        {
            foreach (var image in r.Images)
            {
                var publicId = image.PublicId?.Trim() ?? "";
                var url = image.Url?.Trim() ?? "";
                if (publicId.Length is 0 or > 255 || url.Length > 500 || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
                    || uri.Scheme != Uri.UriSchemeHttps || !ImageExtensionRegex().IsMatch(uri.AbsolutePath))
                {
                    errors["images"] = ["Each photo needs a public id and an https URL to a JPG, PNG or WEBP file."];
                    break;
                }

                images.Add(new ValidRoomImage(publicId, url));
            }

            if (!errors.ContainsKey("images") && images.Select(i => i.PublicId).Distinct().Count() != images.Count)
                errors["images"] = ["The same photo was added more than once."];
        }

        var amenityIds = (r.AmenityIds ?? []).Distinct().ToList();

        var status = RoomStatus.Available;
        DateOnly? availableFrom = null;
        if (forCreate)
        {
            (status, availableFrom) = ValidateStatus(r.Status ?? RoomStatus.Available, r.AvailableFrom, today, errors,
                RoomStatus.Available, RoomStatus.AvailableSoon);
        }

        Throw(errors);
        return new ValidRoom(title, roomCode, roomType!, r.AreaM2!.Value, r.Floor, r.MaxOccupants!.Value, gender!,
            r.MonthlyRent!.Value, r.Deposit!.Value, description, images, amenityIds, status, availableFrom);

        string? Pick(string? value, string field, params string[] allowed)
        {
            var match = allowed.FirstOrDefault(a => string.Equals(a, value?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match is null) errors[field] = [$"Must be one of: {string.Join(", ", allowed)}."];
            return match;
        }
    }

    /// <summary>FR-LIST-04, BR-14: Còn trống, Sắp trống (kèm ngày trống trong 60 ngày tới), Đã cho thuê, Ẩn.</summary>
    public static (string Status, DateOnly? AvailableFrom) ValidateStatusChange(RoomStatusRequest r, DateOnly today)
    {
        var errors = new Dictionary<string, string[]>();
        var result = ValidateStatus(r.Status, r.AvailableFrom, today, errors,
            RoomStatus.Available, RoomStatus.AvailableSoon, RoomStatus.Rented, RoomStatus.Hidden);
        Throw(errors);
        return result;
    }

    private static (string Status, DateOnly? AvailableFrom) ValidateStatus(string? value, DateOnly? availableFrom, DateOnly today,
        Dictionary<string, string[]> errors, params string[] allowed)
    {
        var status = allowed.FirstOrDefault(a => string.Equals(a, value?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (status is null)
        {
            errors["status"] = [$"Status must be one of: {string.Join(", ", allowed)}."];
            return (RoomStatus.Available, null);
        }

        if (status != RoomStatus.AvailableSoon) return (status, null);
        if (availableFrom is not { } date || date <= today || date > today.AddDays(MaxAvailableSoonDays))
            errors["availableFrom"] = [$"Available-from date must be within the next {MaxAvailableSoonDays} days."];
        return (status, availableFrom);
    }

    private static string Collapse(string? value) =>
        string.Join(' ', (value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static void Throw(Dictionary<string, string[]> errors)
    {
        if (errors.Count > 0) throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.") { Errors = errors };
    }

    /// <summary>BR-12: văn bản có số điện thoại hoặc đường link.</summary>
    public static bool ContainsContactInfo(string text) => PhoneInTextRegex().IsMatch(text) || LinkRegex().IsMatch(text);

    /// <summary>
    /// FR-AI-03: văn bản có số tiền (2,500,000 / 2.500.000 / 2500000 / 3,5 triệu / 100k / VND, đồng). Dùng cho mô tả AI viết:
    /// giá nằm cứng trong mô tả sẽ sai khi chủ trọ đổi giá. Số nhỏ như diện tích 20.5, tầng 2, 1.2 km không bị tính.
    /// </summary>
    public static bool ContainsMoneyAmount(string text) => MoneyInTextRegex().IsMatch(text);

    [GeneratedRegex(@"\d{1,3}(?:[.,]\d{3})+(?!\d)|\d{4,}|\d\s*(?:k|tr|triệu|million|thousand)\b|\b(?:vnd|vnđ|đồng|dong)\b|\d\s*đ\b", RegexOptions.IgnoreCase)]
    private static partial Regex MoneyInTextRegex();

    // Số điện thoại Việt Nam viết liền hoặc cách bằng dấu cách/chấm/gạch: 0xxxxxxxxx, +84xxxxxxxxx, 84xxxxxxxxx.
    [GeneratedRegex(@"(?<!\d)(?:\+?84|0)(?:[\s.\-]?\d){9}(?!\d)")]
    private static partial Regex PhoneInTextRegex();

    [GeneratedRegex(@"https?://|www\.|\b[a-z0-9-]+\.(?:com|net|org|vn|info|biz|me|io|xyz|link|site|online)\b|zalo\.me|fb\.com", RegexOptions.IgnoreCase)]
    private static partial Regex LinkRegex();

    [GeneratedRegex(@"\.(?:jpe?g|png|webp)$", RegexOptions.IgnoreCase)]
    private static partial Regex ImageExtensionRegex();
}
