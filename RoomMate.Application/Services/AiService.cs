using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Application.Validators;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;
using RoomMate.Domain.Entities;
using RoomMate.Domain.Enums;
using RoomMate.Domain.Exceptions;
using RoomMate.Domain.Settings;

namespace RoomMate.Application.Services;

/// <summary>
/// FR-AI-01 đến 04. Thứ tự mỗi lần gọi: kiểm tra đầu vào → (tìm kiếm: cache BR-74) → hạn mức người dùng BR-70 → hạn mức gói miễn phí
/// → gọi Gemini → kiểm tra và làm sạch kết quả → ghi log FR-AI-04. Lỗi của AI không trừ lượt và không chặn luồng chính (BR-73).
/// Chỉ gửi câu tìm kiếm, ảnh đồng hồ và thông số phòng tới Gemini; không gửi tên, số điện thoại, email, địa chỉ nhà (BR-72).
/// </summary>
public sealed class AiService(
    IGeminiClient gemini,
    IAiRepository ai,
    ICatalogRepository catalog,
    ICampusRepository campuses,
    IListingRepository listings,
    IRoomSearchRepository search,
    IUnitOfWork unitOfWork,
    IOptions<GeminiSettings> geminiOptions,
    IOptions<CloudinarySettings> cloudinaryOptions,
    TimeProvider timeProvider) : IAiService
{
    private readonly GeminiSettings settings = geminiOptions.Value;
    // Giữ nguyên chữ tiếng Việt (không đổi thành \uXXXX) để Gemini đọc đúng tên xã/phường, tên trường.
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public const string SourceAi = "Ai";
    public const string SourceCache = "Cache";
    public const string SourceKeyword = "Keyword";

    // ---------------- FR-AI-01: tìm kiếm bằng ngôn ngữ tự nhiên ----------------

    public async Task<AiSearchResponse> ParseSearchAsync(AiCaller caller, AiSearchRequest request, CancellationToken ct)
    {
        var query = string.Join(' ', (request.Query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (query.Length is 0 or > 300) throw Invalid("query", "Type what you are looking for (up to 300 characters).");
        if (caller.UserId is null && string.IsNullOrWhiteSpace(caller.DeviceId))
            throw new AppException(400, "DEVICE_ID_REQUIRED", "Send the X-Device-Id header to use AI search without signing in.");
        var deviceId = caller.UserId is null ? caller.DeviceId!.Trim()[..Math.Min(caller.DeviceId.Trim().Length, 100)] : null;

        var now = Now();
        var dayStart = StartOfVietnamDay(now);
        var limit = caller.UserId is null ? settings.GuestDailySearchPerDevice : settings.DailySearchLimit;
        var used = await CountSearchUsageAsync(caller, deviceId, dayStart, ct);

        // BR-74: câu trùng (chữ thường, gộp khoảng trắng) trong 30 ngày dùng lại kết quả, không gọi Gemini, không trừ lượt.
        var normalized = VietnameseText.Normalize(query).ToLowerInvariant();
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
        if (await ai.FindCachedSearchAsync(hash, now.AddDays(-settings.SearchCacheDays), ct) is { } cachedJson
            && JsonSerializer.Deserialize<CachedSearch>(cachedJson, Json) is { } cached)
        {
            ai.AddLog(Log(AiFeature.NlSearch, caller, deviceId, now, success: true, counted: false));
            await unitOfWork.SaveChangesAsync(ct);
            return new AiSearchResponse(SourceCache, cached.Filters, cached.SchoolName, cached.CampusOptions, Math.Max(0, limit - used));
        }

        await EnsureSearchQuotaAsync(caller, deviceId, used, dayStart, ct);

        var reply = await CallAsync(AiFeature.NlSearch, caller, deviceId, now, SearchPrompt(await catalog.GetVisibleAmenitiesAsync(ct), query), ct);
        if (reply is null) return KeywordFallback(query, limit - used);

        CachedSearch result;
        try
        {
            result = await BuildFiltersAsync(JsonSerializer.Deserialize<AiSearchFilters>(reply.Text, Json) ?? new AiSearchFilters(), now, ct);
        }
        catch (Exception ex) when (ex is JsonException or AppException)
        {
            await LogFailureAsync(AiFeature.NlSearch, caller, deviceId, now, reply, "AI_OUTPUT_INVALID", ct);
            return KeywordFallback(query, limit - used);
        }

        var log = Log(AiFeature.NlSearch, caller, deviceId, now, success: true, counted: true, reply);
        log.QueryHash = hash;
        log.Result = JsonSerializer.Serialize(result, Json);
        ai.AddLog(log);
        await unitOfWork.SaveChangesAsync(ct);
        return new AiSearchResponse(SourceAi, result.Filters, result.SchoolName, result.CampusOptions, Math.Max(0, limit - used - 1));
    }

    private async Task<int> CountSearchUsageAsync(AiCaller caller, string? deviceId, DateTime dayStart, CancellationToken ct) =>
        caller.UserId is { } userId
            ? await ai.CountByUserAsync(AiFeature.NlSearch, userId, dayStart, ct)
            : await ai.CountByDeviceAsync(AiFeature.NlSearch, deviceId!, dayStart, ct);

    private async Task EnsureSearchQuotaAsync(AiCaller caller, string? deviceId, int used, DateTime dayStart, CancellationToken ct)
    {
        var limit = caller.UserId is null ? settings.GuestDailySearchPerDevice : settings.DailySearchLimit;
        if (used >= limit) throw QuotaExceeded(dayStart);
        // Khách: thêm giới hạn theo IP để một máy không đổi mã thiết bị mà dùng mãi.
        if (caller.UserId is null && !string.IsNullOrWhiteSpace(caller.IpAddress)
            && await ai.CountByIpAsync(AiFeature.NlSearch, caller.IpAddress, dayStart, ct) >= settings.GuestDailySearchPerIp)
            throw QuotaExceeded(dayStart);
    }

    private static AiSearchResponse KeywordFallback(string query, int remaining) =>
        new(SourceKeyword, new RoomSearchRequest { Q = query.Length > 200 ? query[..200] : query }, null, [], Math.Max(0, remaining));

    /// <summary>Đổi kết quả Gemini thành bộ lọc hợp lệ của GET /api/rooms: bỏ giá trị lạ, làm tròn lên mốc gần nhất, khớp tên trường.</summary>
    private async Task<CachedSearch> BuildFiltersAsync(AiSearchFilters ai, DateTime now, CancellationToken ct)
    {
        var f = new RoomSearchRequest();
        var keyword = Clean(ai.Keyword, 100);
        f.Q = keyword;

        if (Clean(ai.ProvinceName, 100) is { } provinceName)
        {
            var province = (await catalog.GetProvincesAsync(ct)).FirstOrDefault(p => SameName(p.Name, provinceName));
            if (province is not null)
            {
                f.ProvinceCode = province.Code;
                if (Clean(ai.WardName, 100) is { } wardName)
                    f.WardId = (await catalog.GetWardsAsync(province.Code, ct)).FirstOrDefault(w => SameName(w.Name, wardName))?.Id;
            }
        }

        (f.MinRent, f.MaxRent) = Range(ai.MinRent is >= 0 and <= 100_000_000 ? ai.MinRent : null, ai.MaxRent is > 0 and <= 100_000_000 ? ai.MaxRent : null);
        (f.MinArea, f.MaxArea) = Range(ai.MinArea is > 0 and <= 1000 ? ai.MinArea : null, ai.MaxArea is > 0 and <= 1000 ? ai.MaxArea : null);

        string[] roomTypes = [RoomType.BoardingRoom, RoomType.MiniApartment, RoomType.Dormitory, RoomType.WholeHouse];
        var types = (ai.RoomTypes ?? []).Select(t => roomTypes.FirstOrDefault(x => string.Equals(x, t, StringComparison.OrdinalIgnoreCase)))
            .OfType<string>().Distinct().ToList();
        f.RoomTypes = types.Count > 0 ? types : null;

        var amenityIds = new List<int>();
        if (ai.AmenityCodes is { Count: > 0 } codes)
        {
            var byCode = (await catalog.GetVisibleAmenitiesAsync(ct)).ToDictionary(a => a.Code, a => a.Id, StringComparer.OrdinalIgnoreCase);
            amenityIds = codes.Where(c => c is not null && byCode.ContainsKey(c)).Select(c => byCode[c!]).Distinct().Take(20).ToList();
        }

        f.AmenityIds = amenityIds.Count > 0 ? amenityIds : null;
        f.Occupants = ai.Occupants is >= 1 and <= 10 ? (short?)ai.Occupants : null;
        f.Gender = new[] { Gender.Male, Gender.Female }.FirstOrDefault(g => string.Equals(g, ai.Gender, StringComparison.OrdinalIgnoreCase));
        f.NoCurfew = ai.NoCurfew == true ? true : null;
        f.NotSharedWithLandlord = ai.NotSharedWithLandlord == true ? true : null;
        f.AllowPets = ai.AllowPets == true ? true : null;

        var sort = SearchValidator.Sorts.FirstOrDefault(s => string.Equals(s, ai.Sort, StringComparison.OrdinalIgnoreCase));
        var schoolName = Clean(ai.SchoolName, 100);
        var options = new List<CampusSummary>();
        if (schoolName is not null)
        {
            options = (await campuses.MatchSchoolAsync(schoolName, 10, ct))
                .Select(c => new CampusSummary(c.Id, c.Name, c.SchoolName, c.SchoolShortName)).ToList();
            // Khớp đúng một cơ sở: điền sẵn. Nhiều cơ sở: app hỏi người dùng chọn, bộ lọc theo trường áp dụng sau khi chọn.
            if (options.Count == 1)
            {
                f.CampusId = options[0].Id;
                if (ai.MaxMinutes is > 0)
                {
                    f.MaxMinutes = SearchValidator.TravelMinutes.FirstOrDefault(m => m >= ai.MaxMinutes, SearchValidator.TravelMinutes[^1]);
                    f.TravelMode = SearchValidator.TravelModes.FirstOrDefault(m => string.Equals(m, ai.TravelMode, StringComparison.OrdinalIgnoreCase))
                        ?? "motorbike";
                }
                else
                {
                    // "gần Bách Khoa" không nói bán kính: lấy 3 km (chip sửa được) và xếp gần trường nhất trước.
                    var km = ai.RadiusKm is > 0 ? ai.RadiusKm.Value : 3;
                    f.RadiusKm = SearchValidator.RadiiKm.FirstOrDefault(r => r >= km, SearchValidator.RadiiKm[^1]);
                }

                sort ??= "nearest";
            }
        }

        f.Sort = sort == "nearest" && f.CampusId is null ? null : sort;
        SearchValidator.Validate(f, now); // lưới an toàn: bộ lọc trả về luôn dùng được ngay với GET /api/rooms
        return new CachedSearch(f, schoolName, options);
    }

    private static (T? Min, T? Max) Range<T>(T? min, T? max) where T : struct, IComparable<T> =>
        min is { } a && max is { } b && a.CompareTo(b) > 0 ? (b, a) : (min, max);

    private static readonly string[] AdminPrefixes = ["thanh pho ", "tp. ", "tp.", "tp ", "tinh ", "phuong ", "xa ", "dac khu "];

    /// <summary>So tên tỉnh, xã/phường không dấu, bỏ tiền tố hành chính ở đầu ("Thành phố", "Tỉnh", "Phường", "Xã", "Đặc khu").</summary>
    private static bool SameName(string catalogName, string aiName)
    {
        static string Key(string s)
        {
            var key = RemoveDiacritics(s).ToLowerInvariant().Trim();
            foreach (var prefix in AdminPrefixes)
                if (key.StartsWith(prefix, StringComparison.Ordinal)) { key = key[prefix.Length..]; break; }
            return key.Replace(" ", "").Replace(".", "");
        }

        return Key(catalogName) == Key(aiName);
    }

    // ---------------- FR-AI-02: đọc chỉ số đồng hồ ----------------

    public async Task<MeterReadResponse> ReadMeterAsync(Guid userId, MeterReadRequest request, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        var meterType = new[] { "Electricity", "Water" }.FirstOrDefault(t => string.Equals(t, request.MeterType?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (meterType is null) errors["meterType"] = ["Meter type must be Electricity or Water."];
        var imageUrl = CloudinaryImageWithoutMetadata(request.ImageUrl);
        if (imageUrl is null) errors["imageUrl"] = ["Upload the meter photo first and send its Cloudinary https URL."];
        if (errors.Count > 0) throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.") { Errors = errors };

        var now = Now();
        var dayStart = StartOfVietnamDay(now);
        var caller = new AiCaller(userId, null, null);
        var used = await ai.CountByUserAsync(AiFeature.MeterOcr, userId, dayStart, ct);
        if (used >= settings.DailyMeterReadLimit) throw QuotaExceeded(dayStart);

        var reply = await CallAsync(AiFeature.MeterOcr, caller, null, now, MeterPrompt(meterType!, imageUrl!), ct);
        if (reply is null)
            return new MeterReadResponse(null, null, "Reading the photo is not available right now. Please enter the number yourself.",
                settings.DailyMeterReadLimit - used);

        MeterReading? read;
        try
        {
            read = JsonSerializer.Deserialize<MeterReading>(reply.Text, Json);
        }
        catch (JsonException)
        {
            await LogFailureAsync(AiFeature.MeterOcr, caller, null, now, reply, "AI_OUTPUT_INVALID", ct);
            return new MeterReadResponse(null, null, "Reading the photo is not available right now. Please enter the number yourself.",
                settings.DailyMeterReadLimit - used);
        }

        ai.AddLog(Log(AiFeature.MeterOcr, caller, null, now, success: true, counted: true, reply));
        await unitOfWork.SaveChangesAsync(ct);
        var remaining = settings.DailyMeterReadLimit - used - 1;
        // BR-71: không đọc rõ thì để trống ô số và nhắc nhập tay.
        if (read is not { Readable: true, Reading: >= 0 and <= 99_999_999, Confidence: >= 0.6 })
            return new MeterReadResponse(null, read?.Confidence is { } c ? Math.Round(Math.Clamp(c, 0, 1), 2) : null,
                "The meter could not be read clearly. Please enter the number yourself.", remaining);
        return new MeterReadResponse((int)read.Reading!.Value, Math.Round(Math.Clamp(read.Confidence!.Value, 0, 1), 2), null, remaining);
    }

    /// <summary>
    /// Chỉ nhận ảnh trên Cloudinary của RoomMate; thêm phép biến đổi (thu nhỏ còn tối đa 1600 px) để Cloudinary giao ảnh mới
    /// không còn metadata EXIF như vị trí GPS (BR-72) và ảnh gửi Gemini nhỏ gọn.
    /// </summary>
    private string? CloudinaryImageWithoutMetadata(string? url)
    {
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || uri.Host != "res.cloudinary.com" || url!.Length > 500)
            return null;
        var cloud = cloudinaryOptions.Value.CloudName;
        var prefix = string.IsNullOrWhiteSpace(cloud) ? null : $"/{cloud}/image/upload/";
        var path = uri.AbsolutePath;
        var marker = path.IndexOf("/image/upload/", StringComparison.Ordinal);
        if (marker <= 0 || (prefix is not null && !path.StartsWith(prefix, StringComparison.Ordinal))) return null;
        var split = marker + "/image/upload/".Length;
        return $"https://res.cloudinary.com{path[..split]}c_limit,w_1600,h_1600/{path[split..]}";
    }

    // ---------------- FR-AI-03: viết mô tả tin đăng ----------------

    public async Task<ListingDescriptionResponse> WriteDescriptionAsync(Guid landlordId, ListingDescriptionRequest request, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.PropertyId is null) errors["propertyId"] = ["Choose the property this room belongs to."];
        var roomType = new[] { RoomType.BoardingRoom, RoomType.MiniApartment, RoomType.Dormitory, RoomType.WholeHouse }
            .FirstOrDefault(t => string.Equals(t, request.RoomType?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (roomType is null) errors["roomType"] = ["Room type must be BoardingRoom, MiniApartment, Dormitory or WholeHouse."];
        if (request.AreaM2 is not (> 0 and <= 1000)) errors["areaM2"] = ["Area must be between 1 and 1,000 m²."];
        if (request.MonthlyRent is not (> 0 and <= 100_000_000)) errors["monthlyRent"] = ["Monthly rent must be between 1 and 100,000,000 VND."];
        if (request.MaxOccupants is not (>= 1 and <= 20)) errors["maxOccupants"] = ["Maximum occupants must be between 1 and 20."];
        if (request.Deposit is < 0) errors["deposit"] = ["Deposit must not be negative."];
        var gender = new[] { GenderRestriction.Any, GenderRestriction.Male, GenderRestriction.Female }
            .FirstOrDefault(g => string.Equals(g, request.GenderRestriction?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? GenderRestriction.Any;
        if (errors.Count > 0) throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.") { Errors = errors };

        var property = await listings.GetPropertyAsync(request.PropertyId!.Value, landlordId, ct)
            ?? throw new AppException(404, "PROPERTY_NOT_FOUND", "Property not found.");

        var now = Now();
        var dayStart = StartOfVietnamDay(now);
        var caller = new AiCaller(landlordId, null, null);
        var used = await ai.CountByUserAsync(AiFeature.ListingDescription, landlordId, dayStart, ct);
        if (used >= settings.DailyDescriptionLimit) throw QuotaExceeded(dayStart);

        var wanted = (request.AmenityIds ?? []).ToHashSet();
        var amenities = (await catalog.GetVisibleAmenitiesAsync(ct)).Where(a => wanted.Contains(a.Id)).Select(a => a.Name).ToList();
        var nearby = (await search.GetTravelTimesAsync(property.Id, ct)).Where(t => t.StraightLineMeters <= 5000).Take(3)
            .Select(t => new
            {
                campus = $"{t.Campus.SchoolName} - {t.Campus.Name}",
                distanceKm = Math.Round((t.RoadDistanceMeters ?? t.StraightLineMeters) / 1000.0, 1),
                motorbikeMinutes = t.MotorbikeSeconds is { } s ? (int?)Math.Max(1, (int)Math.Round(s / 60.0)) : null,
            }).ToList();

        // BR-72: chỉ thông số phòng và khu vực (xã/phường, tỉnh); không gửi tên dãy, số nhà, tên hay số điện thoại chủ trọ.
        var facts = new
        {
            roomType, areaM2 = request.AreaM2, floor = request.Floor, maxOccupants = request.MaxOccupants, genderRestriction = gender,
            monthlyRentVnd = request.MonthlyRent, depositVnd = request.Deposit,
            electricityPricePerKwhVnd = property.ElectricityPrice,
            water = new { priceVnd = property.WaterPrice, billing = property.WaterBillingType },
            internet = new { feeVnd = property.InternetFee, billing = property.InternetBillingType },
            trash = new { feeVnd = property.TrashFee, billing = property.TrashBillingType },
            parking = new { feeVnd = property.ParkingFee, billing = property.ParkingBillingType },
            curfew = property.CurfewTime?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "none (free hours)",
            sharedWithLandlord = property.SharedWithLandlord, allowPets = property.AllowPets,
            amenities, ward = property.Ward.Name, province = property.Ward.ProvinceName, nearbyCampuses = nearby,
        };

        var reply = await CallAsync(AiFeature.ListingDescription, caller, null, now, DescriptionPrompt(JsonSerializer.Serialize(facts, Json)), ct)
            ?? throw Unavailable();

        string? description = null;
        try
        {
            description = JsonSerializer.Deserialize<GeneratedDescription>(reply.Text, Json)?.Description?.Trim();
        }
        catch (JsonException)
        {
        }

        var words = description?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length ?? 0;
        // BR-75, BR-12: đủ độ dài, không chứa số điện thoại hay đường link; sai thì coi như AI lỗi (không trừ lượt).
        if (description is null || words is < 100 or > 350 || description.Length > 3000 || ListingValidator.ContainsContactInfo(description))
        {
            await LogFailureAsync(AiFeature.ListingDescription, caller, null, now, reply, "AI_OUTPUT_INVALID", ct);
            throw Unavailable();
        }

        ai.AddLog(Log(AiFeature.ListingDescription, caller, null, now, success: true, counted: true, reply));
        await unitOfWork.SaveChangesAsync(ct);
        return new ListingDescriptionResponse(description, settings.DailyDescriptionLimit - used - 1);
    }

    // ---------------- Gọi Gemini, log, hạn mức ----------------

    /// <summary>
    /// Gọi Gemini; null khi không dùng được AI lúc này (chưa cấu hình, hết hạn mức gói miễn phí hôm nay, lỗi, quá 10 giây).
    /// Lời gọi lỗi vẫn được ghi log nhưng không trừ lượt (BR-73).
    /// </summary>
    private async Task<GeminiReply?> CallAsync(string feature, AiCaller caller, string? deviceId, DateTime now, GeminiRequest request, CancellationToken ct)
    {
        if (!gemini.IsConfigured) return null;
        if (await ai.CountGeminiRequestsAsync(StartOfVietnamDay(now), ct) >= settings.ProviderDailyRequestLimit) return null;

        var watch = Stopwatch.StartNew();
        try
        {
            return await gemini.GenerateAsync(request, ct);
        }
        catch (AppException ex) when (!ct.IsCancellationRequested)
        {
            var log = Log(feature, caller, deviceId, now, success: false, counted: false);
            log.Model = gemini.Model;
            log.LatencyMs = (int)watch.ElapsedMilliseconds;
            log.ErrorCode = ex.Code;
            ai.AddLog(log);
            await unitOfWork.SaveChangesAsync(ct);
            return null;
        }
    }

    private async Task LogFailureAsync(string feature, AiCaller caller, string? deviceId, DateTime now, GeminiReply reply, string code, CancellationToken ct)
    {
        var log = Log(feature, caller, deviceId, now, success: false, counted: false, reply);
        log.ErrorCode = code;
        ai.AddLog(log);
        await unitOfWork.SaveChangesAsync(ct);
    }

    private ExternalLog Log(string feature, AiCaller caller, string? deviceId, DateTime now, bool success, bool counted, GeminiReply? reply = null) => new()
    {
        Provider = ExternalProvider.Gemini, Feature = feature, UserId = caller.UserId, DeviceId = deviceId,
        IpAddress = caller.UserId is null ? caller.IpAddress : null,
        Model = reply?.Model, InputTokens = reply?.InputTokens, OutputTokens = reply?.OutputTokens,
        LatencyMs = reply?.LatencyMs, Success = success, CountedTowardQuota = counted, CreatedAt = now,
    };

    private DateTime Now() => timeProvider.GetUtcNow().UtcDateTime;

    /// <summary>BR-70: lượt AI reset lúc 0:00 giờ Việt Nam.</summary>
    private static DateTime StartOfVietnamDay(DateTime utc) => utc.AddHours(7).Date.AddHours(-7);

    private AppException QuotaExceeded(DateTime dayStart) => new(429, "AI_QUOTA_EXCEEDED",
        "You have used all AI requests for today. They reset at midnight; the regular features still work.")
    {
        RetryAfterSeconds = Math.Max(1, (int)Math.Ceiling((dayStart.AddDays(1) - Now()).TotalSeconds)),
    };

    private static AppException Unavailable() =>
        new(503, "AI_UNAVAILABLE", "Writing with AI is temporarily unavailable. Please try again later or write it yourself.");

    private static AppException Invalid(string field, string message) =>
        new(400, "VALIDATION_FAILED", "One or more fields are invalid.") { Errors = new Dictionary<string, string[]> { [field] = [message] } };

    private static string? Clean(string? value, int max)
    {
        var text = string.Join(' ', (value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length == 0 ? null : text.Length > max ? text[..max] : text;
    }

    private static string RemoveDiacritics(string value)
    {
        var decomposed = value.Replace('đ', 'd').Replace('Đ', 'D').Normalize(NormalizationForm.FormD);
        return new string(decomposed.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
    }

    // ---------------- Prompt và schema ----------------

    private static GeminiRequest SearchPrompt(List<Amenity> amenities, string query) => new(
        $$"""
        You turn one room-search sentence from a student in Vietnam (Vietnamese or English) into search filters.
        Only fill a field when the sentence states or clearly implies it; otherwise leave it null. Never guess.
        Money is VND: "triệu"/"tr"/"củ" = 1,000,000; "k"/"nghìn"/"ngàn" = 1,000. "dưới/không quá X" -> maxRent; "trên/từ X" -> minRent;
        "khoảng X" -> minRent 0.9X and maxRent 1.1X. Area in m².
        roomTypes: BoardingRoom (phòng trọ), MiniApartment (chung cư mini, studio), Dormitory (ký túc xá, ở ghép giường tầng), WholeHouse (nhà nguyên căn).
        schoolName: the university or college exactly as written (e.g. "Bách Khoa", "UEH"), only when the user wants to be near it.
        radiusKm / maxMinutes + travelMode (walk, bike, motorbike): only when a distance or travel time is given.
        noCurfew: "giờ giấc tự do", "không giờ giới nghiêm". notSharedWithLandlord: "không chung chủ". allowPets: "nuôi thú cưng".
        gender: Male or Female only when the room must suit that gender ("nam", "nữ").
        occupants: number of people who will live there.
        provinceName / wardName: Vietnamese administrative names when given (e.g. "Hồ Chí Minh", "Bến Nghé").
        amenityCodes: pick only from this list (code: meaning): {{string.Join("; ", amenities.Select(a => $"{a.Code}: {a.Name}"))}}.
        sort: price_asc (rẻ nhất), price_desc, rating (đánh giá cao), newest, nearest (gần trường nhất).
        keyword: only short distinctive words not covered by any field above, otherwise null.
        """,
        query, SearchSchema(amenities.Select(a => a.Code).ToArray()), 0.1);

    private static object SearchSchema(string[] amenityCodes) => new
    {
        type = "OBJECT",
        properties = new Dictionary<string, object>
        {
            ["keyword"] = NullableString(),
            ["provinceName"] = NullableString(),
            ["wardName"] = NullableString(),
            ["schoolName"] = NullableString(),
            ["minRent"] = new { type = "INTEGER", nullable = true },
            ["maxRent"] = new { type = "INTEGER", nullable = true },
            ["minArea"] = new { type = "NUMBER", nullable = true },
            ["maxArea"] = new { type = "NUMBER", nullable = true },
            ["roomTypes"] = new { type = "ARRAY", items = new { type = "STRING", @enum = new[] { "BoardingRoom", "MiniApartment", "Dormitory", "WholeHouse" } } },
            ["amenityCodes"] = new { type = "ARRAY", items = amenityCodes.Length > 0 ? new { type = "STRING", @enum = amenityCodes } : (object)new { type = "STRING" } },
            ["occupants"] = new { type = "INTEGER", nullable = true },
            ["gender"] = new { type = "STRING", nullable = true, @enum = new[] { "Male", "Female" } },
            ["noCurfew"] = new { type = "BOOLEAN", nullable = true },
            ["notSharedWithLandlord"] = new { type = "BOOLEAN", nullable = true },
            ["allowPets"] = new { type = "BOOLEAN", nullable = true },
            ["radiusKm"] = new { type = "NUMBER", nullable = true },
            ["maxMinutes"] = new { type = "INTEGER", nullable = true },
            ["travelMode"] = new { type = "STRING", nullable = true, @enum = new[] { "walk", "bike", "motorbike" } },
            ["sort"] = new { type = "STRING", nullable = true, @enum = new[] { "newest", "price_asc", "price_desc", "rating", "nearest" } },
        },
    };

    private static object NullableString() => new { type = "STRING", nullable = true };

    private static GeminiRequest MeterPrompt(string meterType, string imageUrl) => new(
        $"""
        You read utility meters in Vietnam from a photo. This should be a {(meterType == "Electricity" ? "electricity meter (kWh)" : "water meter (m³)")}.
        Return the whole-number reading of the main counter, reading every digit left to right and keeping leading zeros out of the number.
        Ignore digits after the decimal point, digits in a red window or with a red background, and serial numbers or labels.
        If the photo is not a meter, the counter is cut off, blurry or covered, set readable to false and reading to null.
        confidence: your certainty from 0 to 1 that every digit is right.
        """,
        $"Read this {meterType.ToLowerInvariant()} meter.",
        new
        {
            type = "OBJECT",
            properties = new Dictionary<string, object>
            {
                ["readable"] = new { type = "BOOLEAN" },
                ["reading"] = new { type = "INTEGER", nullable = true },
                ["confidence"] = new { type = "NUMBER" },
            },
            required = new[] { "readable", "reading", "confidence" },
        },
        0, imageUrl);

    private static GeminiRequest DescriptionPrompt(string factsJson) => new(
        """
        You write rental listing descriptions in English for a student room-finding app in Vietnam.
        Write 150 to 250 words of plain text in 3 or 4 short paragraphs, friendly and factual, for students.
        Cover the room, the monthly costs (rent, deposit, electricity, water, internet, trash, parking with how each is billed),
        the house rules (curfew, living with the landlord, pets), the amenities and every nearby campus with its distance.
        Use ONLY the facts in the JSON. Do not add amenities, distances, travel times, nearby places, prices, discounts, rules or promises
        that are not in it, and do not describe furniture, condition, noise or the neighbourhood. Write ward, province and campus names exactly as given, keeping Vietnamese diacritics.
        Mention prices in VND as given (e.g. 2,500,000 VND/month); a fee of 0 means free. If curfew is "none", say the hours are free.
        Do not include phone numbers, links, emails, social media, the landlord's name or a street address. No markdown, no headings, no emoji.
        """,
        "Room facts (JSON):\n" + factsJson,
        new
        {
            type = "OBJECT",
            properties = new Dictionary<string, object> { ["description"] = new { type = "STRING" } },
            required = new[] { "description" },
        },
        0.9);

    // ---------------- Kiểu dữ liệu nội bộ ----------------

    private sealed record AiSearchFilters(
        string? Keyword = null, string? ProvinceName = null, string? WardName = null, string? SchoolName = null,
        long? MinRent = null, long? MaxRent = null, decimal? MinArea = null, decimal? MaxArea = null,
        List<string>? RoomTypes = null, List<string?>? AmenityCodes = null, int? Occupants = null, string? Gender = null,
        bool? NoCurfew = null, bool? NotSharedWithLandlord = null, bool? AllowPets = null,
        double? RadiusKm = null, int? MaxMinutes = null, string? TravelMode = null, string? Sort = null);

    /// <summary>Kết quả lưu trong external_logs.result để dùng lại (BR-74).</summary>
    private sealed record CachedSearch(RoomSearchRequest Filters, string? SchoolName, List<CampusSummary> CampusOptions);

    private sealed record MeterReading(bool Readable, long? Reading, double? Confidence);

    private sealed record GeneratedDescription(string? Description);
}
