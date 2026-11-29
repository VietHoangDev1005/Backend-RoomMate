using System.Text.Json;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Application.Validators;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;
using RoomMate.Domain.Entities;
using RoomMate.Domain.Enums;
using RoomMate.Domain.Exceptions;

namespace RoomMate.Application.Services;

public sealed class RoomSearchService(
    IRoomSearchRepository search,
    ICatalogRepository catalog,
    ICampusRepository campuses,
    IUserRepository users,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : IRoomSearchService
{
    /// <summary>BR-21.</summary>
    public const int PageSize = 20;

    /// <summary>BR-37.</summary>
    public const int MaxSaved = 200;

    /// <summary>FR-SRCH-06: số pin tối đa trên bản đồ mỗi lần tải.</summary>
    public const int MaxMapPins = 500;

    /// <summary>FR-SRCH-10.</summary>
    public const int ViewedHistorySize = 50;

    /// <summary>FR-SRCH-09: mặc định 100 kWh mỗi phòng mỗi tháng.</summary>
    public const int DefaultKwh = 100;

    // shortcut: SRS không cho người dùng nhập số m³ nước; dùng mức giả định 4 m³/người/tháng và báo WaterAssumed. Đổi nếu SRS quy định số khác.
    public const decimal AssumedWaterM3PerPerson = 4m;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<PagedResponse<RoomCardResponse>> SearchAsync(RoomSearchRequest request, CancellationToken ct)
    {
        var now = Now();
        var filter = await ValidateAsync(request, now, ct);
        var (rooms, total) = await search.SearchAsync(filter, request.Page, PageSize, ct);

        // Lọc theo trường thì thẻ phòng kèm khoảng cách, thời gian đi tới cơ sở đó.
        var travel = filter.CampusId is { } campusId
            ? await search.GetTravelToCampusAsync(rooms.Select(r => r.PropertyId), campusId, ct)
            : [];
        return new PagedResponse<RoomCardResponse>(
            rooms.Select(r => ToCard(r, now) with { Campus = travel.TryGetValue(r.PropertyId, out var t) ? ToTravel(t) : null }).ToList(),
            request.Page, PageSize, total);
    }

    public async Task<List<MapPinResponse>> GetMapAsync(RoomSearchRequest request, CancellationToken ct)
    {
        var filter = await ValidateAsync(request, Now(), ct);
        return (await search.GetMapPinsAsync(filter, MaxMapPins, ct))
            .Select(p => new MapPinResponse(p.PropertyId, p.PropertyName, p.Latitude, p.Longitude, p.MinRent, p.RoomCount, p.HasFeatured))
            .ToList();
    }

    private async Task<RoomSearchFilter> ValidateAsync(RoomSearchRequest request, DateTime now, CancellationToken ct)
    {
        var filter = SearchValidator.Validate(request, now);
        if (filter.CampusId is { } id && await campuses.GetVisibleAsync(id, ct) is null)
            throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.")
            { Errors = new Dictionary<string, string[]> { ["campusId"] = ["The selected campus does not exist."] } };
        return filter;
    }

    public async Task<RoomDetailResponse> GetDetailAsync(Guid roomId, Guid? userId, string? deviceId, CancellationToken ct)
    {
        var room = await FindOpenableAsync(roomId, ct);
        var now = Now();

        // BR-26: Khách được tính theo mã thiết bị app/web gửi lên; không có mã thì không tính.
        var viewerKey = userId is { } u ? $"u:{u}" : string.IsNullOrWhiteSpace(deviceId) ? null : $"d:{deviceId.Trim()}";
        if (viewerKey is { Length: <= 80 } && userId != room.Property.LandlordId)
            await search.RecordViewAsync(room.Id, viewerKey, now, ct);

        var amenityIds = room.AmenityIds.ToHashSet();
        // BR-83: tiện ích đã ẩn vẫn hiển thị ở phòng đã chọn nó.
        var amenities = (await catalog.GetAllAmenitiesAsync(ct)).Where(a => amenityIds.Contains(a.Id))
            .Select(a => new AmenityResponse(a.Id, a.Code, a.NameVi, a.NameEn, a.Icon)).ToList();
        var (active, ratingAverage, ratingCount) = await search.GetLandlordStatsAsync(room.Property.LandlordId, ct);
        var travel = (await search.GetTravelTimesAsync(room.PropertyId, ct)).Select(ToTravel).ToList();
        var saved = userId is { } id && await search.IsFavoriteAsync(id, room.Id, ct);

        var p = room.Property;
        var landlord = p.Landlord;
        return new RoomDetailResponse(
            room.Id, room.Title, room.RoomCode, room.RoomType, room.AreaM2, room.Floor, room.MaxOccupants, room.GenderRestriction,
            room.MonthlyRent, room.Deposit, room.Description, Images(room).Select(i => new RoomImageResponse(i.PublicId, i.Url)).ToList(),
            amenities, room.Status, room.AvailableFrom, room.RatingAverage, room.RatingCount, IsFeatured(room, now), saved, room.UpdatedAt,
            new PublicPropertyResponse(p.Id, p.Name, p.AddressLine, p.WardId, p.Ward.Name, p.Ward.ProvinceCode, p.Ward.ProvinceName,
                p.Location.Y, p.Location.X, p.ElectricityPrice, p.WaterPrice, p.WaterBillingType, p.InternetFee, p.InternetBillingType,
                p.TrashFee, p.TrashBillingType, p.ParkingFee, p.ParkingBillingType, p.CurfewTime?.ToString("HH:mm"),
                p.SharedWithLandlord, p.AllowPets),
            new PublicLandlordResponse(landlord.Id, landlord.FullName, landlord.AvatarUrl, landlord.CreatedAt, active, ratingAverage, ratingCount),
            travel);
    }

    public async Task<PhoneRevealResponse> RevealPhoneAsync(Guid roomId, Guid userId, CancellationToken ct)
    {
        var room = await FindOpenableAsync(roomId, ct);
        var user = await users.GetByIdAsync(userId, ct) ?? throw new AppException(401, "UNAUTHORIZED", "Please sign in again.");
        if (user.Status == UserStatus.Locked)
            throw new AppException(403, "ACCOUNT_LOCKED", $"Your account has been locked. Reason: {user.LockReason}");

        search.AddEvent(new RoomEvent { RoomId = room.Id, ViewerKey = $"u:{userId}", EventType = RoomEventType.PhoneReveal, CreatedAt = Now() });
        await unitOfWork.SaveChangesAsync(ct);
        // Database bắt buộc Chủ trọ có số điện thoại (ck_users_landlord_phone).
        return new PhoneRevealResponse(room.Property.Landlord.Phone!);
    }

    public async Task<CostEstimateResponse> EstimateCostAsync(Guid roomId, int occupants, int? electricityKwh, decimal? waterM3, CancellationToken ct)
    {
        var room = await FindOpenableAsync(roomId, ct);
        var errors = new Dictionary<string, string[]>();
        if (occupants < 1 || occupants > room.MaxOccupants) errors["occupants"] = [$"Occupants must be between 1 and {room.MaxOccupants} for this room."];
        if (electricityKwh is < 0 or > 5000) errors["electricityKwh"] = ["Electricity must be between 0 and 5,000 kWh."];
        if (waterM3 is < 0 or > 500) errors["waterM3"] = ["Water must be between 0 and 500 m³."];
        if (errors.Count > 0) throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.") { Errors = errors };

        var p = room.Property;
        var kwh = electricityKwh ?? DefaultKwh;
        var assumed = waterM3 is null && p.WaterBillingType == WaterBillingType.PerCubicMeter;
        var m3 = waterM3 ?? AssumedWaterM3PerPerson * occupants;

        // BR-56 (bảng 12.6a), áp cho một tháng với số người và số điện, nước người dùng nhập.
        var lines = new List<CostLine>
        {
            new("Rent", room.MonthlyRent, "Monthly rent"),
            new("Electricity", kwh * p.ElectricityPrice, $"{kwh} kWh × {p.ElectricityPrice:N0}"),
            p.WaterBillingType switch
            {
                WaterBillingType.PerCubicMeter => new CostLine("Water", (long)Math.Round(m3 * p.WaterPrice, MidpointRounding.AwayFromZero),
                    $"{m3:0.#} m³ × {p.WaterPrice:N0}" + (assumed ? $" (assumed {AssumedWaterM3PerPerson:0.#} m³ per person)" : "")),
                WaterBillingType.PerPerson => new CostLine("Water", occupants * p.WaterPrice, $"{occupants} × {p.WaterPrice:N0} per person"),
                _ => new CostLine("Water", p.WaterPrice, "Fixed per room"),
            },
            Fee("Internet", p.InternetFee, p.InternetBillingType, occupants),
            Fee("Trash", p.TrashFee, p.TrashBillingType, occupants),
            Fee("Parking", p.ParkingFee, p.ParkingBillingType, occupants),
        };
        var total = lines.Sum(l => l.Amount);
        var perPerson = (long)Math.Ceiling(total / (decimal)occupants / 1000m) * 1000;
        return new CostEstimateResponse(occupants, kwh, m3, assumed, lines, total, perPerson);

        static CostLine Fee(string item, long price, string billing, int people) => billing == FeeBillingType.PerPerson
            ? new CostLine(item, price * people, $"{people} × {price:N0} per person")
            : new CostLine(item, price, "Per room");
    }

    public async Task SaveAsync(Guid userId, Guid roomId, CancellationToken ct)
    {
        await FindOpenableAsync(roomId, ct);
        if (await search.IsFavoriteAsync(userId, roomId, ct)) return;
        if (await search.CountFavoritesAsync(userId, ct) >= MaxSaved)
            throw new AppException(409, "SAVED_LIMIT_REACHED", $"You can save at most {MaxSaved} listings. Remove some to save new ones.");

        search.AddFavorite(new Favorite { UserId = userId, RoomId = roomId, CreatedAt = Now() });
        // Hai request lưu cùng lúc: khóa chính (user_id, room_id) chặn bản thứ hai (409 qua ExceptionMiddleware).
        await unitOfWork.SaveChangesAsync(ct);
    }

    public Task UnsaveAsync(Guid userId, Guid roomId, CancellationToken ct) => search.RemoveFavoriteAsync(userId, roomId, ct);

    public async Task<List<SavedRoomResponse>> GetSavedAsync(Guid userId, CancellationToken ct)
    {
        var now = Now();
        return (await search.GetFavoritesAsync(userId, ct)).Select(x => new SavedRoomResponse(ToCard(x.Room, now), IsOpenable(x.Room), x.At)).ToList();
    }

    public async Task<List<SavedRoomResponse>> GetViewedAsync(Guid userId, CancellationToken ct)
    {
        var now = Now();
        return (await search.GetViewedAsync($"u:{userId}", ViewedHistorySize, ct))
            .Select(x => new SavedRoomResponse(ToCard(x.Room, now), IsOpenable(x.Room), x.At)).ToList();
    }

    // ----- Hỗ trợ -----

    private async Task<Room> FindOpenableAsync(Guid roomId, CancellationToken ct) =>
        await search.GetOpenableRoomAsync(roomId, ct) ?? throw new AppException(404, "ROOM_NOT_FOUND", "Room not found.");

    /// <summary>Giống điều kiện của GetOpenableRoomAsync, áp cho phòng đã đọc kèm IgnoreQueryFilters.</summary>
    private static bool IsOpenable(Room r) =>
        r.DeletedAt is null && r.Property.DeletedAt is null && r.Property.Landlord.DeletedAt is null
        && r.ApprovalStatus == ApprovalStatus.Approved && r.Status != RoomStatus.Hidden
        && r.Property.Landlord.Status == UserStatus.Active;

    private static bool IsFeatured(Room r, DateTime now) => r.BoostEndsAt > now;

    private static CampusTravelResponse ToTravel(PropertyCampusTravel t) => new(
        t.CampusId, t.Campus.SchoolName, t.Campus.SchoolShortName, t.Campus.Name, t.StraightLineMeters,
        Minutes(t.WalkSeconds), Minutes(t.BikeSeconds), Minutes(t.MotorbikeSeconds));

    private static int? Minutes(int? seconds) => seconds is { } s ? (int)Math.Ceiling(s / 60.0) : null;

    private static List<ValidRoomImage> Images(Room r) => JsonSerializer.Deserialize<List<ValidRoomImage>>(r.Images, Json) ?? [];

    private static RoomCardResponse ToCard(Room r, DateTime now) => new(
        r.Id, r.Title, Images(r).FirstOrDefault()?.Url, r.RoomType, r.AreaM2, r.MonthlyRent, r.MaxOccupants, r.GenderRestriction,
        r.Status, r.AvailableFrom, r.PropertyId, r.Property.AddressLine, r.Property.Ward.Name, r.Property.Ward.ProvinceName,
        r.Property.Location.Y, r.Property.Location.X, r.RatingAverage, r.RatingCount, IsFeatured(r, now), r.UpdatedAt);

    private DateTime Now() => timeProvider.GetUtcNow().UtcDateTime;
}
