using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Application.Services;
using RoomMate.Domain.Exceptions;
using RoomMate.Domain.Settings;

namespace RoomMate.Infrastructure.ExternalServices;

/// <summary>
/// Danh mục đơn vị hành chính Việt Nam từ hai nguồn mở, độc lập với nhau:
/// - Chính: ThangLeQuoc/vietnamese-provinces-database (MIT), cập nhật theo từng nghị quyết (ví dụ NQ 388/NQ-UBTVQH16 lập 12 phường
///   ở Bắc Ninh từ 20/9/2026). Đối chiếu ngày 28/11/2026: khớp 34 tỉnh, 3.321 xã/phường với provinces.open-api.vn.
/// - Phụ: provinces.open-api.vn: tra xã cũ sang xã mới (from-legacy, to-legacies) và đối chiếu chéo. Nguồn này chậm hơn
///   (chưa có 22 phường mới của Bắc Ninh và Đồng Nai năm 2026), nên chỗ lệch chỉ ghi chú, không ghi đè nguồn chính.
/// </summary>
public sealed class VietnamDivisionSource : IAdministrativeDivisionSource
{
    private readonly HttpClient http;
    private readonly WardSyncSettings settings;

    public VietnamDivisionSource(IOptions<WardSyncSettings> options)
    {
        settings = options.Value;
        // HttpClient dùng lâu dài; PooledConnectionLifetime để vẫn nhận DNS mới của nguồn.
        http = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(15) })
        {
            Timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds),
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("RoomMate-WardSync/1.0");
    }

    // ----- Nguồn chính -----

    private sealed record DatasetProvince(string Code, string FullName, List<DatasetWard> Wards);

    private sealed record DatasetWard(string Code, string FullName, string ProvinceCode);

    // ----- provinces.open-api.vn -----

    private sealed record ApiProvince(
        [property: JsonPropertyName("code")] int Code,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("division_type")] string DivisionType);

    private sealed record ApiWard(
        [property: JsonPropertyName("code")] int Code,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("division_type")] string DivisionType,
        [property: JsonPropertyName("province_code")] int ProvinceCode);

    private sealed record ApiLegacyMatch([property: JsonPropertyName("ward")] ApiWard Ward);

    public async Task<DivisionSnapshot> FetchAsync(CancellationToken ct)
    {
        var dataset = await GetAsync<List<DatasetProvince>>(settings.DatasetUrl, ct);
        var provinces = new List<DivisionProvince>();
        var wards = new List<DivisionWard>();
        foreach (var p in dataset)
        {
            provinces.Add(ToProvince(p.Code, p.FullName));
            wards.AddRange((p.Wards ?? []).Select(ToWard));
        }

        var snapshot = new DivisionSnapshot(provinces, wards, []);
        await CrossCheckAsync(snapshot, ct);
        return snapshot;
    }

    public async Task<List<int>> FindVerifiedSuccessorsAsync(int legacyCode, string legacyName, CancellationToken ct)
    {
        var matches = await GetAsync<List<ApiLegacyMatch>>(OpenApi($"w/from-legacy/?legacy_code={legacyCode}"), ct);
        var verified = new List<int>();
        foreach (var candidate in matches.Select(m => m.Ward.Code).Distinct())
        {
            // Đối chiếu chiều ngược lại: xã mới phải liệt kê xã cũ đúng mã và đúng tên (mã cũ có thể trùng mã của xã khác).
            var legacies = await GetAsync<List<ApiWard>>(OpenApi($"w/{candidate}/to-legacies/"), ct);
            if (legacies.Any(l => l.Code == legacyCode && SameName(l.Name, legacyName))) verified.Add(candidate);
        }

        return verified;
    }

    /// <summary>So nguồn chính với provinces.open-api.vn; mọi chỗ lệch ghi vào CrossCheckNotes để Admin xem trong log.</summary>
    private async Task CrossCheckAsync(DivisionSnapshot primary, CancellationToken ct)
    {
        List<ApiWard> other;
        try
        {
            other = await GetAsync<List<ApiWard>>(OpenApi("w/"), ct);
        }
        catch (AppException ex)
        {
            primary.CrossCheckNotes.Add($"Cross-check skipped: {ex.Message}");
            return;
        }

        var mine = primary.Wards.ToDictionary(w => w.Code);
        var theirs = other.GroupBy(w => w.Code).ToDictionary(g => g.Key, g => g.First());
        var onlyMine = mine.Keys.Except(theirs.Keys).ToList();
        var onlyTheirs = theirs.Keys.Except(mine.Keys).ToList();
        var differs = mine.Values.Where(w => theirs.TryGetValue(w.Code, out var t)
                && (w.ProvinceCode != t.ProvinceCode || !SameName(w.Name, t.Name)))
            .Select(w => $"{w.Code} '{w.Name}' vs '{theirs[w.Code].Name}'")
            .ToList();

        if (onlyMine.Count + onlyTheirs.Count + differs.Count == 0)
        {
            primary.CrossCheckNotes.Add($"Cross-check OK: {mine.Count} wards match provinces.open-api.vn");
            return;
        }

        if (onlyMine.Count > 0) primary.CrossCheckNotes.Add($"Cross-check: {onlyMine.Count} ward codes missing at provinces.open-api.vn, e.g. {string.Join(", ", onlyMine.Take(5))}");
        if (onlyTheirs.Count > 0) primary.CrossCheckNotes.Add($"Cross-check: {onlyTheirs.Count} ward codes only at provinces.open-api.vn, e.g. {string.Join(", ", onlyTheirs.Take(5))}");
        if (differs.Count > 0) primary.CrossCheckNotes.Add($"Cross-check: {differs.Count} wards differ in name or province, e.g. {string.Join("; ", differs.Take(5))}");
    }

    private string OpenApi(string path) => settings.OpenApiBaseUrl.TrimEnd('/') + "/" + path;

    private async Task<T> GetAsync<T>(string url, CancellationToken ct)
    {
        try
        {
            using var res = await http.GetAsync(url, ct);
            res.EnsureSuccessStatusCode();
            return await res.Content.ReadFromJsonAsync<T>(ct) ?? throw new InvalidDataException("Empty response.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException { CancellationToken.IsCancellationRequested: false }
                                       or System.Text.Json.JsonException or InvalidDataException or FormatException)
        {
            throw new AppException(503, "WARD_SOURCE_UNAVAILABLE", $"The administrative division source failed on '{url}': {ex.Message}");
        }
    }

    /// <summary>Mã không phải số thì trả 0 để bước kiểm tra của WardSyncService từ chối cả lần đồng bộ.</summary>
    private static int ParseCode(string? code) => int.TryParse(code, out var value) ? value : 0;

    private static readonly (string Prefix, string Type)[] ProvincePrefixes = [("Thành phố ", "thành phố trung ương"), ("Tỉnh ", "tỉnh")];

    private static readonly (string Prefix, string Type)[] WardPrefixes = [("Phường ", "phường"), ("Xã ", "xã"), ("Đặc khu ", "đặc khu")];

    private static DivisionProvince ToProvince(string code, string fullName)
    {
        var (name, type) = Classify(fullName, ProvincePrefixes);
        return new DivisionProvince(ParseCode(code), name, type);
    }

    private static DivisionWard ToWard(DatasetWard w)
    {
        var (name, type) = Classify(w.FullName, WardPrefixes);
        return new DivisionWard(ParseCode(w.Code), name, type, ParseCode(w.ProvinceCode));
    }

    /// <summary>
    /// Loại đơn vị lấy từ tên đầy đủ, không phân biệt hoa thường; tiền tố được viết lại đúng chuẩn (nguồn có "xã Bắc Sơn", mã 06325).
    /// Tiền tố lạ trả nguyên văn để bước kiểm tra của WardSyncService từ chối cả lần đồng bộ, không đoán.
    /// </summary>
    private static (string Name, string Type) Classify(string? fullName, (string Prefix, string Type)[] prefixes)
    {
        var value = (fullName ?? "").Trim();
        foreach (var (prefix, type) in prefixes)
            if (value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return (prefix + value[prefix.Length..], type);
        return (value, value);
    }

    private static bool SameName(string a, string b) =>
        string.Equals(VietnameseText.Normalize(a), VietnameseText.Normalize(b), StringComparison.OrdinalIgnoreCase);
}
