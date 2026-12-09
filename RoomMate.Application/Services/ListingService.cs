using System.Text.Json;
using NetTopologySuite.Geometries;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Application.Validators;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;
using RoomMate.Domain.Entities;
using RoomMate.Domain.Enums;
using RoomMate.Domain.Exceptions;

namespace RoomMate.Application.Services;

public sealed class CatalogService(ICatalogRepository catalog, ICampusRepository campuses) : ICatalogService
{
    public async Task<List<CampusResponse>> GetCampusesAsync(string? query, CancellationToken ct) =>
        (await campuses.SearchAsync(query, includeHidden: false, ct)).Select(AdminCatalogService.ToResponse).ToList();

    public Task<List<ProvinceResponse>> GetProvincesAsync(CancellationToken ct) => catalog.GetProvincesAsync(ct);

    public Task<List<WardResponse>> GetWardsAsync(string provinceCode, CancellationToken ct) => catalog.GetWardsAsync(provinceCode, ct);

    public async Task<WardDetailResponse?> GetWardAsync(int id, CancellationToken ct)
    {
        var ward = await catalog.GetWardAsync(id, ct);
        if (ward is null) return null;

        // Đi theo chuỗi sáp nhập (xã A -> B -> C) tới xã/phường đang dùng; giới hạn số bước để dữ liệu vòng lặp không treo request.
        var current = ward;
        for (var step = 0; step < 10 && current is { RetiredAt: not null, ReplacedById: { } next }; step++)
            current = await catalog.GetWardAsync(next, ct);

        var currentDetail = ward.RetiredAt is not null && current is { RetiredAt: null } && current.Id != ward.Id ? ToDetail(current, null) : null;
        return ToDetail(ward, currentDetail);
    }

    private static WardDetailResponse ToDetail(Ward w, WardDetailResponse? current) =>
        new(w.Id, w.Code, w.Name, w.Kind, w.ProvinceCode, w.ProvinceName, w.ProvinceKind, w.RetiredAt, w.ReplacedById, current);

    public async Task<List<AmenityResponse>> GetAmenitiesAsync(CancellationToken ct) =>
        (await catalog.GetVisibleAmenitiesAsync(ct)).Select(a => new AmenityResponse(a.Id, a.Code, a.Name, a.Icon)).ToList();
}

public sealed class ListingService(
    IListingRepository listings,
    ICatalogRepository catalog,
    IUserRepository users,
    ITravelTimeRepository travel,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : IListingService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    // Việt Nam không có giờ mùa hè nên UTC+7 cố định đúng quanh năm.
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    // ----- Dãy trọ (FR-LIST-01) -----

    public async Task<PropertyResponse> CreatePropertyAsync(Guid landlordId, PropertyRequest request, CancellationToken ct)
    {
        await EnsureCanPostAsync(landlordId, ct);
        var input = ListingValidator.ValidateProperty(request);
        var ward = await GetWardAsync(input.WardId, ct);
        var now = Now();

        var property = new Property { LandlordId = landlordId, CreatedAt = now };
        Apply(property, input);
        property.UpdatedAt = now;
        listings.AddProperty(property);
        await unitOfWork.SaveChangesAsync(ct);
        // BR-22: khoảng cách chim bay tính ngay để lọc theo bán kính dùng được luôn; thời gian đi do TravelTimeJob tính sau.
        await travel.RefreshStraightLinesAsync(property.Id, null, ct);

        property.Ward = ward;
        return ToResponse(property, 0);
    }

    public async Task<List<PropertyResponse>> GetPropertiesAsync(Guid landlordId, CancellationToken ct) =>
        (await listings.GetPropertiesAsync(landlordId, ct)).Select(x => ToResponse(x.Property, x.RoomCount)).ToList();

    public async Task<PropertyResponse> GetPropertyAsync(Guid landlordId, Guid propertyId, CancellationToken ct)
    {
        var property = await FindPropertyAsync(landlordId, propertyId, ct);
        return ToResponse(property, await listings.CountRoomsAsync(property.Id, ct));
    }

    public async Task<PropertyResponse> UpdatePropertyAsync(Guid landlordId, Guid propertyId, PropertyRequest request, CancellationToken ct)
    {
        await EnsureCanPostAsync(landlordId, ct);
        var property = await FindPropertyAsync(landlordId, propertyId, ct);
        var input = ListingValidator.ValidateProperty(request);
        if (input.WardId != property.WardId) property.Ward = await GetWardAsync(input.WardId, ct);
        var now = Now();

        var addressChanged = input.AddressLine != property.AddressLine || input.WardId != property.WardId;
        var locationChanged = !SameLocation(property.Location, input.Latitude, input.Longitude);
        Apply(property, input);
        property.UpdatedAt = now;

        // BR-11: sửa địa chỉ hoặc vị trí ghim đưa mọi phòng Đã duyệt về Chờ duyệt. Giá điện nước, phí dịch vụ thì không.
        if (addressChanged || locationChanged) await listings.ResubmitApprovedRoomsAsync(property.Id, now, ct);
        // BR-22: thời gian đi đến trường tính lại khi vị trí ghim thay đổi.
        if (locationChanged)
        {
            await listings.ClearTravelTimesAsync(property.Id, ct);
            property.TravelTimesComputedAt = null;
        }

        await unitOfWork.SaveChangesAsync(ct);
        if (locationChanged) await travel.RefreshStraightLinesAsync(property.Id, null, ct);
        return ToResponse(property, await listings.CountRoomsAsync(property.Id, ct));
    }

    public async Task DeletePropertyAsync(Guid landlordId, Guid propertyId, CancellationToken ct)
    {
        var property = await FindPropertyAsync(landlordId, propertyId, ct);
        // BR-17: không xóa được khi còn lượt thuê hoạt động; xóa mềm nên đánh giá và hóa đơn cũ vẫn giữ.
        // shortcut: kiểm tra rồi mới xóa, không khóa dòng; một lượt thuê tạo đúng lúc đó vẫn lọt. Cần khóa khi có tạo lượt thuê.
        if (await listings.PropertyHasActiveTenancyAsync(property.Id, ct))
            throw new AppException(409, "ACTIVE_TENANCY", "This property has a room with an active tenancy. End the tenancy before deleting it.");

        var now = Now();
        await listings.SoftDeleteRoomsAsync(property.Id, now, ct);
        property.DeletedAt = now;
        await unitOfWork.SaveChangesAsync(ct);
    }

    // ----- Phòng (FR-LIST-02 đến FR-LIST-06) -----

    public async Task<RoomResponse> CreateRoomAsync(Guid landlordId, Guid propertyId, RoomRequest request, CancellationToken ct)
    {
        await EnsureCanPostAsync(landlordId, ct);
        var property = await FindPropertyAsync(landlordId, propertyId, ct);
        var now = Now();
        var input = ListingValidator.ValidateRoom(request, Today(now), forCreate: true);
        await EnsureAmenitiesAsync(input.AmenityIds, [], ct);
        await EnsureRoomCodeFreeAsync(property.Id, input.RoomCode, null, ct);

        // BR-11: tin mới bắt đầu ở Chờ duyệt.
        var room = new Room
        {
            PropertyId = property.Id,
            Status = input.Status,
            AvailableFrom = input.AvailableFrom,
            ApprovalStatus = ApprovalStatus.PendingReview,
            RejectionReasons = [],
            SubmittedAt = now,
            LastConfirmedAt = now,
            CreatedAt = now,
            UpdatedAt = now,
        };
        Apply(room, input);
        listings.AddRoom(room);
        await unitOfWork.SaveChangesAsync(ct);

        room.Property = property;
        return ToResponse(room);
    }

    public async Task<List<RoomResponse>> GetRoomsAsync(Guid landlordId, Guid? propertyId, string? approvalStatus, string? status, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        approvalStatus = Normalize(approvalStatus, "approvalStatus", errors,
            ApprovalStatus.PendingReview, ApprovalStatus.Approved, ApprovalStatus.Rejected, ApprovalStatus.Suspended);
        status = Normalize(status, "status", errors, RoomStatus.Available, RoomStatus.AvailableSoon, RoomStatus.Rented, RoomStatus.Hidden);
        if (errors.Count > 0) throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.") { Errors = errors };

        return (await listings.GetRoomsAsync(landlordId, propertyId, approvalStatus, status, ct)).Select(ToResponse).ToList();
    }

    public async Task<RoomResponse> GetRoomAsync(Guid landlordId, Guid roomId, CancellationToken ct) =>
        ToResponse(await FindRoomAsync(landlordId, roomId, ct));

    public async Task<RoomStatsResponse> GetRoomStatsAsync(Guid landlordId, Guid roomId, CancellationToken ct)
    {
        await FindRoomAsync(landlordId, roomId, ct);
        return await listings.GetRoomStatsAsync(roomId, Now(), ct);
    }

    public async Task<RoomResponse> UpdateRoomAsync(Guid landlordId, Guid roomId, RoomRequest request, CancellationToken ct)
    {
        await EnsureCanPostAsync(landlordId, ct);
        var room = await FindRoomAsync(landlordId, roomId, ct);
        var now = Now();
        var input = ListingValidator.ValidateRoom(request, Today(now), forCreate: false);
        // BR-83: tiện ích đã chọn trước khi bị ẩn vẫn giữ được.
        await EnsureAmenitiesAsync(input.AmenityIds, room.AmenityIds, ct);
        await EnsureRoomCodeFreeAsync(room.PropertyId, input.RoomCode, room.Id, ct);

        var imagesJson = JsonSerializer.Serialize(input.Images, JsonOptions);
        var keyFieldsChanged = input.Title != room.Title || input.Description != room.Description
            || input.MonthlyRent != room.MonthlyRent || input.Deposit != room.Deposit || !SameJson(imagesJson, room.Images);

        // BR-11: tin Đã duyệt sửa trường quan trọng thì về Chờ duyệt; BR-18: tin Bị từ chối sửa là gửi duyệt lại.
        if ((room.ApprovalStatus == ApprovalStatus.Approved && keyFieldsChanged) || room.ApprovalStatus == ApprovalStatus.Rejected)
        {
            room.ApprovalStatus = ApprovalStatus.PendingReview;
            room.RejectionReasons = [];
            room.RejectionNote = null;
            room.SubmittedAt = now;
        }

        Apply(room, input);
        room.LastConfirmedAt = now;
        room.UpdatedAt = now;
        await unitOfWork.SaveChangesAsync(ct);
        return ToResponse(room);
    }

    public async Task<RoomResponse> UpdateRoomStatusAsync(Guid landlordId, Guid roomId, RoomStatusRequest request, CancellationToken ct)
    {
        var room = await FindRoomAsync(landlordId, roomId, ct);
        var now = Now();
        var (status, availableFrom) = ListingValidator.ValidateStatusChange(request, Today(now));

        // BR-14: phòng đang có lượt thuê thì không mở cho thuê lại; kết thúc lượt thuê sẽ tự chuyển Còn trống.
        if (status is RoomStatus.Available or RoomStatus.AvailableSoon && await listings.RoomHasActiveTenancyAsync(room.Id, ct))
            throw new AppException(409, "ACTIVE_TENANCY", "This room has an active tenancy. End the tenancy before listing it again.");

        room.Status = status;
        room.AvailableFrom = availableFrom;
        room.LastConfirmedAt = now;
        room.UpdatedAt = now;
        await unitOfWork.SaveChangesAsync(ct);
        return ToResponse(room);
    }

    public async Task<RoomResponse> ConfirmRoomAvailableAsync(Guid landlordId, Guid roomId, CancellationToken ct)
    {
        var room = await FindRoomAsync(landlordId, roomId, ct);
        if (await listings.RoomHasActiveTenancyAsync(room.Id, ct))
            throw new AppException(409, "ACTIVE_TENANCY", "This room has an active tenancy, so it is not available.");

        // BR-15: xác nhận lại thì tin hiển thị lại (phòng bị tự ẩn về Còn trống), không cần duyệt.
        var now = Now();
        if (room.Status is RoomStatus.Hidden or RoomStatus.Rented)
        {
            room.Status = RoomStatus.Available;
            room.AvailableFrom = null;
        }

        room.LastConfirmedAt = now;
        room.UpdatedAt = now;
        await unitOfWork.SaveChangesAsync(ct);
        return ToResponse(room);
    }

    public async Task DeleteRoomAsync(Guid landlordId, Guid roomId, CancellationToken ct)
    {
        var room = await FindRoomAsync(landlordId, roomId, ct);
        // BR-17 (cùng giới hạn kiểm tra-rồi-xóa như DeletePropertyAsync).
        if (await listings.RoomHasActiveTenancyAsync(room.Id, ct))
            throw new AppException(409, "ACTIVE_TENANCY", "This room has an active tenancy. End the tenancy before deleting it.");

        room.DeletedAt = Now();
        await unitOfWork.SaveChangesAsync(ct);
    }

    // ----- Hỗ trợ -----

    /// <summary>BR-10: chỉ Chủ trọ đã xác minh email, có họ tên và số điện thoại mới tạo, sửa được dãy trọ và phòng.</summary>
    private async Task EnsureCanPostAsync(Guid landlordId, CancellationToken ct)
    {
        var user = await users.GetByIdAsync(landlordId, ct) ?? throw new AppException(401, "UNAUTHORIZED", "Please sign in again.");
        if (user.Status == UserStatus.Locked)
            throw new AppException(403, "ACCOUNT_LOCKED", $"Your account has been locked. Reason: {user.LockReason}");
        if (!user.IsVerified || string.IsNullOrWhiteSpace(user.FullName) || string.IsNullOrWhiteSpace(user.Phone))
            throw new AppException(403, "PROFILE_INCOMPLETE", "Verify your email and add your full name and phone number before posting listings.");
    }

    private async Task<Property> FindPropertyAsync(Guid landlordId, Guid propertyId, CancellationToken ct) =>
        await listings.GetPropertyAsync(propertyId, landlordId, ct)
        ?? throw new AppException(404, "PROPERTY_NOT_FOUND", "Property not found.");

    private async Task<Room> FindRoomAsync(Guid landlordId, Guid roomId, CancellationToken ct) =>
        await listings.GetRoomAsync(roomId, landlordId, ct)
        ?? throw new AppException(404, "ROOM_NOT_FOUND", "Room not found.");

    /// <summary>Chỉ chọn mới được xã/phường đang dùng; dãy trọ đang ở xã/phường đã bị sáp nhập vẫn giữ được khi sửa thông tin khác.</summary>
    private async Task<Ward> GetWardAsync(int wardId, CancellationToken ct)
    {
        var ward = await catalog.GetWardAsync(wardId, ct) ?? throw Invalid("wardId", "The selected ward does not exist.");
        if (ward.RetiredAt is not null)
            throw Invalid("wardId", "This ward no longer exists after an administrative merger. Choose the ward it now belongs to.");
        return ward;
    }

    /// <summary>
    /// BR-12: mã phòng là cách chủ trọ và người thuê gọi phòng trong một dãy (lịch xem, tin nhắn, hóa đơn) nên không được trùng
    /// trong cùng dãy, không phân biệt hoa thường. Phòng không có mã thì không cần kiểm tra. Hai request song song vẫn bị unique
    /// index ux_rooms_property_room_code chặn (409 DUPLICATE_RECORD qua ExceptionMiddleware).
    /// </summary>
    private async Task EnsureRoomCodeFreeAsync(Guid propertyId, string? roomCode, Guid? exceptRoomId, CancellationToken ct)
    {
        if (roomCode is null || !await listings.RoomCodeTakenAsync(propertyId, roomCode, exceptRoomId, ct)) return;
        throw new AppException(409, "ROOM_CODE_TAKEN", "Another room in this property already uses this room code.")
        {
            Errors = new Dictionary<string, string[]> { ["roomCode"] = ["Another room in this property already uses this room code."] },
        };
    }

    private async Task EnsureAmenitiesAsync(List<int> ids, List<int> alreadySelected, CancellationToken ct)
    {
        if (ids.Count == 0) return;
        var visible = (await catalog.GetVisibleAmenitiesAsync(ct)).Select(a => a.Id).ToHashSet();
        if (ids.Any(id => !visible.Contains(id) && !alreadySelected.Contains(id)))
            throw Invalid("amenityIds", "One or more amenities do not exist.");
    }

    private static void Apply(Property p, ValidProperty v)
    {
        p.Name = v.Name;
        p.AddressLine = v.AddressLine;
        p.WardId = v.WardId;
        if (!SameLocation(p.Location, v.Latitude, v.Longitude)) p.Location = new Point(v.Longitude, v.Latitude) { SRID = 4326 };
        p.ElectricityPrice = v.ElectricityPrice;
        p.WaterPrice = v.WaterPrice;
        p.WaterBillingType = v.WaterBillingType;
        p.InternetFee = v.InternetFee;
        p.InternetBillingType = v.InternetBillingType;
        p.TrashFee = v.TrashFee;
        p.TrashBillingType = v.TrashBillingType;
        p.ParkingFee = v.ParkingFee;
        p.ParkingBillingType = v.ParkingBillingType;
        p.CurfewTime = v.CurfewTime;
        p.SharedWithLandlord = v.SharedWithLandlord;
        p.AllowPets = v.AllowPets;
    }

    private static void Apply(Room r, ValidRoom v)
    {
        r.Title = v.Title;
        r.RoomCode = v.RoomCode;
        r.RoomType = v.RoomType;
        r.AreaM2 = v.AreaM2;
        r.Floor = v.Floor;
        r.MaxOccupants = v.MaxOccupants;
        r.GenderRestriction = v.GenderRestriction;
        r.MonthlyRent = v.MonthlyRent;
        r.Deposit = v.Deposit;
        r.Description = v.Description;
        r.Images = JsonSerializer.Serialize(v.Images, JsonOptions);
        r.AmenityIds = v.AmenityIds;
    }

    private static bool SameLocation(Point? location, double latitude, double longitude) =>
        location is not null && location.Y == latitude && location.X == longitude;

    // jsonb trả về có thể khác khoảng trắng và thứ tự khóa so với chuỗi đã gửi, nên so sánh sau khi đọc lại.
    private static bool SameJson(string a, string b) =>
        JsonSerializer.Serialize(JsonSerializer.Deserialize<List<ValidRoomImage>>(a, JsonOptions), JsonOptions)
        == JsonSerializer.Serialize(JsonSerializer.Deserialize<List<ValidRoomImage>>(b, JsonOptions), JsonOptions);

    private static string? Normalize(string? value, string field, Dictionary<string, string[]> errors, params string[] allowed)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var match = allowed.FirstOrDefault(a => string.Equals(a, value.Trim(), StringComparison.OrdinalIgnoreCase));
        if (match is null) errors[field] = [$"Must be one of: {string.Join(", ", allowed)}."];
        return match;
    }

    private static AppException Invalid(string field, string message) =>
        new(400, "VALIDATION_FAILED", "One or more fields are invalid.") { Errors = new Dictionary<string, string[]> { [field] = [message] } };

    internal static PropertyResponse ToResponse(Property p, int roomCount) => new(
        p.Id, p.Name, p.AddressLine, p.WardId, p.Ward.Name, p.Ward.ProvinceCode, p.Ward.ProvinceName, p.Ward.RetiredAt is not null,
        p.Location.Y, p.Location.X, p.ElectricityPrice, p.WaterPrice, p.WaterBillingType,
        p.InternetFee, p.InternetBillingType, p.TrashFee, p.TrashBillingType, p.ParkingFee, p.ParkingBillingType,
        p.CurfewTime?.ToString("HH:mm"), p.SharedWithLandlord, p.AllowPets, roomCount, p.CreatedAt, p.UpdatedAt);

    internal static RoomResponse ToResponse(Room r) => new(
        r.Id, r.PropertyId, r.Property.Name, r.Title, r.RoomCode, r.RoomType, r.AreaM2, r.Floor, r.MaxOccupants, r.GenderRestriction,
        r.MonthlyRent, r.Deposit, r.Description,
        (JsonSerializer.Deserialize<List<ValidRoomImage>>(r.Images, JsonOptions) ?? []).Select(i => new RoomImageResponse(i.PublicId, i.Url)).ToList(),
        r.AmenityIds, r.Status, r.AvailableFrom, r.ApprovalStatus, r.RejectionReasons, r.RejectionNote,
        r.SubmittedAt, r.ReviewedAt, r.LastConfirmedAt, r.RatingAverage, r.RatingCount, r.BoostEndsAt, r.CreatedAt, r.UpdatedAt);

    private DateTime Now() => timeProvider.GetUtcNow().UtcDateTime;

    /// <summary>Ngày hôm nay theo giờ Việt Nam (mốc 60 ngày của BR-14).</summary>
    private static DateOnly Today(DateTime utcNow) => DateOnly.FromDateTime(utcNow + VietnamOffset);
}
