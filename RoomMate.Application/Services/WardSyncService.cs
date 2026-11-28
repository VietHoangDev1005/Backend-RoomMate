using Microsoft.Extensions.Options;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.Entities;
using RoomMate.Domain.Enums;
using RoomMate.Domain.Exceptions;
using RoomMate.Domain.Settings;

namespace RoomMate.Application.Services;

/// <summary>
/// Đồng bộ bảng wards với danh mục hiện hành (khóa = mã đơn vị hành chính của Nhà nước). Không bao giờ xóa dòng: xã/phường
/// không còn trong danh mục được đánh dấu retired_at và trỏ tới xã/phường tiếp nhận, để dãy trọ cũ vẫn hiển thị đúng.
/// </summary>
public sealed class WardSyncService(
    IAdministrativeDivisionSource source,
    ICatalogRepository catalog,
    IUnitOfWork unitOfWork,
    IOptions<WardSyncSettings> options,
    TimeProvider timeProvider) : IWardSyncService
{
    // Job nền và Admin có thể bấm đồng bộ cùng lúc; một API chạy một instance nên khóa trong bộ nhớ là đủ.
    private static readonly SemaphoreSlim Gate = new(1, 1);

    private static readonly Dictionary<string, string> WardKinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["phường"] = WardKind.Ward,
        ["xã"] = WardKind.Commune,
        ["đặc khu"] = WardKind.SpecialZone,
    };

    private static readonly Dictionary<string, string> ProvinceKinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["thành phố trung ương"] = ProvinceKind.City,
        ["thành phố trực thuộc trung ương"] = ProvinceKind.City,
        ["tỉnh"] = ProvinceKind.Province,
    };

    private sealed record Incoming(string Code, string Name, string Kind, string ProvinceCode, string ProvinceName, string ProvinceKind);

    public async Task<WardSyncResult> SyncAsync(CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try
        {
            return await SyncCoreAsync(ct);
        }
        finally
        {
            Gate.Release();
        }
    }

    private async Task<WardSyncResult> SyncCoreAsync(CancellationToken ct)
    {
        var settings = options.Value;
        var snapshot = await source.FetchAsync(ct);
        var incoming = Validate(snapshot, settings.MinWards);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var warnings = new List<string>(snapshot.CrossCheckNotes);

        var existing = (await catalog.GetAllWardsForSyncAsync(ct)).ToDictionary(w => w.Code);
        var byCode = new Dictionary<string, Ward>();
        int added = 0, updated = 0, reactivated = 0;

        foreach (var inc in incoming)
        {
            if (existing.TryGetValue(inc.Code, out var ward))
            {
                if (ward.Name != inc.Name || ward.Kind != inc.Kind || ward.ProvinceCode != inc.ProvinceCode
                    || ward.ProvinceName != inc.ProvinceName || ward.ProvinceKind != inc.ProvinceKind)
                {
                    // Mã giữ nguyên nhưng tên/tỉnh đổi: ví dụ xã cũ giữ mã khi được nhập thêm xã khác, hoặc tỉnh lên thành phố.
                    warnings.Add($"Updated {ward.Code}: {ward.Name}, {ward.ProvinceName} -> {inc.Name}, {inc.ProvinceName}");
                    ward.Name = inc.Name;
                    ward.Kind = inc.Kind;
                    ward.ProvinceCode = inc.ProvinceCode;
                    ward.ProvinceName = inc.ProvinceName;
                    ward.ProvinceKind = inc.ProvinceKind;
                    updated++;
                }

                if (ward.RetiredAt is not null)
                {
                    ward.RetiredAt = null;
                    ward.ReplacedById = null;
                    ward.ReplacedBy = null;
                    reactivated++;
                }
            }
            else
            {
                ward = new Ward
                {
                    Code = inc.Code, Name = inc.Name, Kind = inc.Kind,
                    ProvinceCode = inc.ProvinceCode, ProvinceName = inc.ProvinceName, ProvinceKind = inc.ProvinceKind,
                };
                catalog.AddWard(ward);
                added++;
            }

            byCode[inc.Code] = ward;
        }

        // Xã/phường đang dùng mà không còn trong danh mục: bị sáp nhập hoặc giải thể.
        var activeBefore = existing.Values.Count(w => w.RetiredAt is null);
        var retiring = existing.Values.Where(w => w.RetiredAt is null && !byCode.ContainsKey(w.Code)).ToList();
        var unresolved = 0;
        foreach (var ward in retiring)
        {
            ward.RetiredAt = now;
            var successors = int.TryParse(ward.Code, out var legacyCode)
                ? (await source.FindVerifiedSuccessorsAsync(legacyCode, ward.Name, ct)).Select(WardCode).Distinct().ToList()
                : [];
            // Chỉ nhận khi có đúng một xã/phường tiếp nhận và nó có trong danh mục mới; xã bị chia cho nhiều nơi thì để Admin xem.
            if (successors.Count == 1 && byCode.TryGetValue(successors[0], out var successor))
            {
                ward.ReplacedBy = successor;
                warnings.Add($"Retired {ward.Code} {ward.Name} ({ward.ProvinceName}) -> {successor.Code} {successor.Name} ({successor.ProvinceName})");
            }
            else
            {
                unresolved++;
                warnings.Add($"Retired {ward.Code} {ward.Name} ({ward.ProvinceName}) without a verified successor ({successors.Count} candidates)");
            }
        }

        if (activeBefore > 0 && unresolved * 100 > activeBefore * settings.MaxUnresolvedRetirePercent)
            throw new AppException(502, "WARD_SYNC_REJECTED",
                $"Sync rejected: {unresolved} of {activeBefore} active wards would be retired without a verified successor. Nothing was changed.");

        await unitOfWork.SaveChangesAsync(ct);
        return new WardSyncResult(now, incoming.Select(i => i.ProvinceCode).Distinct().Count(), incoming.Count,
            added, updated, reactivated, retiring.Count, unresolved, warnings);
    }

    /// <summary>Kiểm tra toàn bộ dữ liệu nguồn trước khi đụng vào database; sai một chỗ là bỏ cả lần đồng bộ.</summary>
    private static List<Incoming> Validate(DivisionSnapshot snapshot, int minWards)
    {
        var problems = new List<string>();
        var provinces = new Dictionary<int, (string Name, string Kind)>();

        if (snapshot.Provinces.Count is < 1 or > 100) problems.Add($"Unexpected province count {snapshot.Provinces.Count}.");
        foreach (var p in snapshot.Provinces)
        {
            var name = Clean(p.Name);
            if (p.Code is <= 0 or > 99) problems.Add($"Invalid province code {p.Code}.");
            if (name.Length is 0 or > 100) problems.Add($"Invalid province name for {p.Code}.");
            if (!ProvinceKinds.TryGetValue(Clean(p.DivisionType), out var kind)) problems.Add($"Unknown province type '{p.DivisionType}' for {p.Code}.");
            if (!provinces.TryAdd(p.Code, (name, kind ?? ""))) problems.Add($"Duplicate province code {p.Code}.");
        }

        if (snapshot.Wards.Count < minWards) problems.Add($"Only {snapshot.Wards.Count} wards received, expected at least {minWards}.");
        var result = new List<Incoming>();
        var seen = new HashSet<int>();
        foreach (var w in snapshot.Wards)
        {
            var name = Clean(w.Name);
            if (w.Code is <= 0 or > 9_999_999) problems.Add($"Invalid ward code {w.Code}.");
            if (!seen.Add(w.Code)) problems.Add($"Duplicate ward code {w.Code}.");
            if (name.Length is 0 or > 100) problems.Add($"Invalid ward name for {w.Code}.");
            if (!WardKinds.TryGetValue(Clean(w.DivisionType), out var kind)) problems.Add($"Unknown ward type '{w.DivisionType}' for {w.Code}.");
            if (!provinces.TryGetValue(w.ProvinceCode, out var province)) problems.Add($"Ward {w.Code} belongs to unknown province {w.ProvinceCode}.");
            if (kind is not null && province.Name is not null)
                result.Add(new Incoming(WardCode(w.Code), name, kind, w.ProvinceCode.ToString("D2"), province.Name, province.Kind));
        }

        foreach (var code in provinces.Keys.Where(code => snapshot.Wards.All(w => w.ProvinceCode != code)))
            problems.Add($"Province {code} has no wards.");

        if (problems.Count > 0)
            throw new AppException(502, "WARD_SYNC_REJECTED",
                $"Sync rejected, source data failed {problems.Count} checks. Nothing was changed. First: {string.Join(" ", problems.Take(5))}");
        return result;
    }

    /// <summary>Mã xã theo Quyết định 19/2025/QĐ-TTg có 5 chữ số (ví dụ 00004); nguồn trả số nguyên nên bù số 0.</summary>
    private static string WardCode(int code) => code.ToString("D5");

    private static string Clean(string? value) => VietnameseText.Normalize(value);
}
