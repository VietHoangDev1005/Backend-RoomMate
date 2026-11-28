using System.Globalization;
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

/// <summary>FR-ADM-07, BR-81, BR-83. Mỗi thao tác ghi một dòng audit_logs cùng transaction với thay đổi.</summary>
public sealed class AdminCatalogService(
    ICatalogRepository catalog,
    ICampusRepository campuses,
    IAuditLogRepository audit,
    ITravelTimeRepository travel,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : IAdminCatalogService
{
    public const int MaxImportRows = 2000;

    private static readonly string[] ImportHeader =
        ["school_name", "school_short_name", "school_name_en", "campus_name", "address", "ward_code", "latitude", "longitude"];

    // ----- Tiện ích -----

    public async Task<List<AdminAmenityResponse>> GetAmenitiesAsync(CancellationToken ct) =>
        (await catalog.GetAllAmenitiesAsync(ct)).Select(ToResponse).ToList();

    public async Task<AdminAmenityResponse> CreateAmenityAsync(Guid adminId, AmenityRequest request, CancellationToken ct)
    {
        var input = AdminValidator.ValidateAmenity(request);
        var amenity = new Amenity { Code = input.Code };
        Apply(amenity, input);
        catalog.AddAmenity(amenity);
        // Id do database cấp nên nhật ký dùng mã (duy nhất, không đổi) để ghi cùng một lần lưu. Mã trùng: 409 qua ExceptionMiddleware.
        Log(adminId, AuditAction.CreateAmenity, AuditTarget.Amenity, amenity.Code, null, ToResponse(amenity));
        await unitOfWork.SaveChangesAsync(ct);
        return ToResponse(amenity);
    }

    public async Task<AdminAmenityResponse> UpdateAmenityAsync(Guid adminId, int id, AmenityRequest request, CancellationToken ct)
    {
        var amenity = await FindAmenityAsync(id, ct);
        var input = AdminValidator.ValidateAmenity(request);
        // Mã là khóa client dùng để chọn icon/bản dịch, không đổi sau khi tạo.
        if (input.Code != amenity.Code) throw Invalid("code", "Amenity code cannot be changed.");

        var before = ToResponse(amenity);
        Apply(amenity, input);
        Log(adminId, AuditAction.UpdateAmenity, AuditTarget.Amenity, amenity.Code, before, ToResponse(amenity));
        await unitOfWork.SaveChangesAsync(ct);
        return ToResponse(amenity);
    }

    public async Task<AdminAmenityResponse> SetAmenityHiddenAsync(Guid adminId, int id, bool hidden, CancellationToken ct)
    {
        var amenity = await FindAmenityAsync(id, ct);
        var before = ToResponse(amenity);
        amenity.IsHidden = hidden;
        Log(adminId, AuditAction.UpdateAmenity, AuditTarget.Amenity, amenity.Code, before, ToResponse(amenity));
        await unitOfWork.SaveChangesAsync(ct);
        return ToResponse(amenity);
    }

    // ----- Cơ sở trường -----

    public async Task<List<CampusResponse>> GetCampusesAsync(string? query, CancellationToken ct) =>
        (await campuses.SearchAsync(query, includeHidden: true, ct)).Select(ToResponse).ToList();

    public async Task<CampusResponse> CreateCampusAsync(Guid adminId, CampusRequest request, CancellationToken ct)
    {
        var input = AdminValidator.ValidateCampus(request);
        var ward = await GetActiveWardAsync(input.WardId, ct);
        var now = Now();
        var campus = new Campus { Id = Guid.CreateVersion7(), CreatedAt = now };
        Apply(campus, input, now);
        campus.Ward = ward;
        campuses.Add(campus);

        Log(adminId, AuditAction.CreateCampus, AuditTarget.Campus, campus.Id.ToString(), null, ToResponse(campus));
        await unitOfWork.SaveChangesAsync(ct);
        await RecomputeTravelAsync(campus.Id, ct);
        return ToResponse(campus);
    }

    public async Task<CampusResponse> UpdateCampusAsync(Guid adminId, Guid id, CampusRequest request, CancellationToken ct)
    {
        var campus = await FindCampusAsync(id, ct);
        var input = AdminValidator.ValidateCampus(request);
        if (input.WardId != campus.WardId) campus.Ward = await GetActiveWardAsync(input.WardId, ct);

        var before = ToResponse(campus);
        Apply(campus, input, Now());
        Log(adminId, AuditAction.UpdateCampus, AuditTarget.Campus, campus.Id.ToString(), before, ToResponse(campus));
        await unitOfWork.SaveChangesAsync(ct);
        if (before.Latitude != input.Latitude || before.Longitude != input.Longitude) await RecomputeTravelAsync(campus.Id, ct);
        return ToResponse(campus);
    }

    public async Task<CampusResponse> SetCampusHiddenAsync(Guid adminId, Guid id, bool hidden, CancellationToken ct)
    {
        var campus = await FindCampusAsync(id, ct);
        var before = ToResponse(campus);
        campus.IsHidden = hidden;
        campus.UpdatedAt = Now();
        Log(adminId, AuditAction.UpdateCampus, AuditTarget.Campus, campus.Id.ToString(), before, ToResponse(campus));
        await unitOfWork.SaveChangesAsync(ct);
        // Cơ sở ẩn thì các dòng cũ chỉ bị lọc khi đọc; hiện lại thì tính lại vì lúc bị ẩn nó không được ghi khoảng cách mới.
        if (before.IsHidden && !hidden) await RecomputeTravelAsync(campus.Id, ct);
        return ToResponse(campus);
    }

    public async Task<CampusImportResult> ImportCampusesAsync(Guid adminId, string csv, CancellationToken ct)
    {
        List<string[]> rows;
        try
        {
            rows = CsvParser.Parse(csv);
        }
        catch (FormatException ex)
        {
            throw Invalid("file", ex.Message);
        }

        if (rows.Count < 2) throw Invalid("file", "The CSV file needs a header row and at least one campus.");
        var header = rows[0].Select(h => h.Trim().ToLowerInvariant()).ToArray();
        if (!header.SequenceEqual(ImportHeader))
            throw Invalid("file", $"The header row must be: {string.Join(",", ImportHeader)}");
        if (rows.Count - 1 > MaxImportRows) throw Invalid("file", $"Import at most {MaxImportRows} campuses per file.");

        // Kiểm tra mọi dòng trước khi ghi: một dòng sai là bỏ cả file.
        var errors = new Dictionary<string, string[]>();
        var parsed = new List<(ValidCampus Campus, string WardCode)>();
        for (var i = 1; i < rows.Count; i++)
        {
            var cells = rows[i];
            var line = $"row{i + 1}";
            if (cells.Length != ImportHeader.Length) { errors[line] = [$"Expected {ImportHeader.Length} columns, found {cells.Length}."]; continue; }

            var lat = double.TryParse(cells[6], NumberStyles.Float, CultureInfo.InvariantCulture, out var la) ? la : (double?)null;
            var lon = double.TryParse(cells[7], NumberStyles.Float, CultureInfo.InvariantCulture, out var lo) ? lo : (double?)null;
            try
            {
                // WardId tạm = 0, gán sau khi tra mã xã/phường.
                var campus = AdminValidator.ValidateCampus(new CampusRequest(cells[0], cells[1], cells[2], null, cells[3], cells[4], 0, lat, lon));
                parsed.Add((campus, cells[5].Trim()));
            }
            catch (AppException ex) when (ex.Errors is not null)
            {
                errors[line] = ex.Errors.SelectMany(e => e.Value).ToArray();
            }
        }

        var wards = (await catalog.GetActiveWardsByCodeAsync(parsed.Select(p => p.WardCode), ct)).ToDictionary(w => w.Code);
        for (var i = 0; i < parsed.Count; i++)
            if (!wards.ContainsKey(parsed[i].WardCode))
                errors[$"ward_code {parsed[i].WardCode}"] = ["No active ward has this code."];

        var keys = parsed.Select(p => Key(p.Campus.SchoolName, p.Campus.Name)).ToList();
        if (keys.Distinct().Count() != keys.Count) errors["file"] = ["The same school and campus name appear more than once."];
        if (errors.Count > 0) throw new AppException(400, "VALIDATION_FAILED", "The CSV file has invalid rows. Nothing was imported.") { Errors = errors };

        var existing = (await campuses.GetAllForImportAsync(ct)).GroupBy(c => Key(c.SchoolName, c.Name)).ToDictionary(g => g.Key, g => g.First());
        var now = Now();
        int created = 0, updated = 0;
        var moved = new List<Guid>();
        foreach (var (input, wardCode) in parsed)
        {
            var ward = wards[wardCode];
            var withWard = input with { WardId = ward.Id };
            if (existing.TryGetValue(Key(input.SchoolName, input.Name), out var campus))
            {
                // Giữ logo đã có vì CSV không có cột logo.
                if (campus.Location.Y != input.Latitude || campus.Location.X != input.Longitude) moved.Add(campus.Id);
                Apply(campus, withWard with { SchoolLogoUrl = campus.SchoolLogoUrl }, now);
                updated++;
            }
            else
            {
                campus = new Campus { Id = Guid.CreateVersion7(), CreatedAt = now };
                Apply(campus, withWard, now);
                campuses.Add(campus);
                moved.Add(campus.Id);
                created++;
            }
        }

        var result = new CampusImportResult(created, updated);
        Log(adminId, AuditAction.ImportCampuses, AuditTarget.Campus, "csv", null, result);
        await unitOfWork.SaveChangesAsync(ct);
        foreach (var campusId in moved) await RecomputeTravelAsync(campusId, ct);
        return result;
    }

    // ----- Hỗ trợ -----

    /// <summary>
    /// BR-23: cơ sở trường mới, dời vị trí hoặc hiện lại: ghi lại khoảng cách chim bay tới các dãy trọ trong 10 km và đánh dấu
    /// các dãy trọ đó chờ TravelTimeJob tính lại thời gian đi.
    /// </summary>
    private async Task RecomputeTravelAsync(Guid campusId, CancellationToken ct)
    {
        await travel.ResetCampusAsync(campusId, ct);
        await travel.RefreshStraightLinesAsync(null, campusId, ct);
    }

    private static string Key(string school, string name) => (school + "|" + name).ToLowerInvariant();

    private async Task<Amenity> FindAmenityAsync(int id, CancellationToken ct) =>
        await catalog.GetAmenityAsync(id, ct) ?? throw new AppException(404, "AMENITY_NOT_FOUND", "Amenity not found.");

    private async Task<Campus> FindCampusAsync(Guid id, CancellationToken ct) =>
        await campuses.GetWithWardAsync(id, ct) ?? throw new AppException(404, "CAMPUS_NOT_FOUND", "Campus not found.");

    private async Task<Ward> GetActiveWardAsync(int wardId, CancellationToken ct)
    {
        var ward = await catalog.GetWardAsync(wardId, ct);
        if (ward is null || ward.RetiredAt is not null) throw Invalid("wardId", "The selected ward does not exist.");
        return ward;
    }

    private static void Apply(Amenity a, ValidAmenity v)
    {
        a.NameVi = v.NameVi;
        a.NameEn = v.NameEn;
        a.Icon = v.Icon;
        a.SortOrder = v.SortOrder;
    }

    private static void Apply(Campus c, ValidCampus v, DateTime now)
    {
        c.SchoolName = v.SchoolName;
        c.SchoolShortName = v.SchoolShortName;
        c.SchoolNameEn = v.SchoolNameEn;
        c.SchoolLogoUrl = v.SchoolLogoUrl;
        c.Name = v.Name;
        c.Address = v.Address;
        c.WardId = v.WardId;
        if (c.Location is null || c.Location.Y != v.Latitude || c.Location.X != v.Longitude)
            c.Location = new Point(v.Longitude, v.Latitude) { SRID = 4326 };
        c.UpdatedAt = now;
    }

    private void Log(Guid adminId, string action, string targetType, string targetId, object? before, object? after) =>
        audit.Add(new AuditLog
        {
            ActorId = adminId, Action = action, TargetType = targetType, TargetId = targetId,
            OldData = before is null ? null : JsonSerializer.Serialize(before, Json),
            NewData = after is null ? null : JsonSerializer.Serialize(after, Json),
            CreatedAt = Now(),
        });

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static AppException Invalid(string field, string message) =>
        new(400, "VALIDATION_FAILED", "One or more fields are invalid.") { Errors = new Dictionary<string, string[]> { [field] = [message] } };

    private DateTime Now() => timeProvider.GetUtcNow().UtcDateTime;

    internal static AdminAmenityResponse ToResponse(Amenity a) => new(a.Id, a.Code, a.NameVi, a.NameEn, a.Icon, a.SortOrder, a.IsHidden);

    internal static CampusResponse ToResponse(Campus c) => new(
        c.Id, c.SchoolName, c.SchoolShortName, c.SchoolNameEn, c.SchoolLogoUrl, c.Name, c.Address,
        c.WardId, c.Ward.Name, c.Ward.ProvinceName, c.Location.Y, c.Location.X, c.IsHidden);
}
