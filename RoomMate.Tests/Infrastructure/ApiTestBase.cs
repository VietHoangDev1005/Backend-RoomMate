using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RoomMate.Infrastructure.DBContext;

namespace RoomMate.Tests.Infrastructure;

/// <summary>Các lớp test dùng chung một ApiFactory (một database test), chạy tuần tự.</summary>
[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "Api";
}

/// <summary>Hàm hỗ trợ gọi API cho các lớp test.</summary>
[Collection(ApiCollection.Name)]
public abstract class ApiTestBase
{
    protected const string GoodPassword = "Phongtro@2026";
    protected readonly ApiFactory Api;
    protected readonly HttpClient Client;

    protected ApiTestBase(ApiFactory api)
    {
        Api = api;
        Client = api.CreateClient();

        // Chặn chắc chắn: test chỉ được chạy trên database test riêng, không bao giờ trên Supabase.
        using var scope = api.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.GetDbConnection().Database;
        Assert.Equal(ApiFactory.TestDatabase, database);
    }

    protected static string NewEmail() => $"user.{Guid.NewGuid():N}"[..20] + "@example.com";

    protected static string NewIp() => $"10.{Random.Shared.Next(256)}.{Random.Shared.Next(256)}.{Random.Shared.Next(1, 255)}";

    /// <summary>Số di động ngẫu nhiên dạng 09xxxxxxxx.</summary>
    protected static string NewPhone() => "09" + Random.Shared.Next(0, 100_000_000).ToString("D8");

    protected static object Tenant(string email) =>
        new { role = "Tenant", email, password = GoodPassword, fullName = "Test User", acceptTerms = true };

    protected Task<HttpResponseMessage> Register(object body, string? ip = null) => Post("/api/auth/register", body, ip ?? NewIp());

    protected Task<HttpResponseMessage> Resend(string email) => Post("/api/auth/register/resend-otp", new { email }, NewIp());

    protected Task<HttpResponseMessage> Verify(string email, string code) => Post("/api/auth/register/verify-otp", new { email, code }, NewIp());

    /// <summary>Đăng ký + xác minh một tài khoản; trả về phiên đăng nhập.</summary>
    protected async Task<JsonElement> CreateVerifiedAccount(string email, string? phone = null, string role = "Tenant")
    {
        var res = await Register(new { role, email, password = GoodPassword, fullName = "Test User", phone, acceptTerms = true });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var verify = await Verify(email, Api.Emails.LastCodeFor(email));
        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);
        return await Json(verify);
    }

    protected Task<HttpResponseMessage> Post(string url, object? body, string? ip = null, string? accessToken = null) =>
        Send(HttpMethod.Post, url, body ?? new { }, accessToken, ip);

    protected Task<HttpResponseMessage> Send(HttpMethod method, string url, object? body, string? accessToken, string? ip = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null) request.Content = JsonContent.Create(body);
        request.Headers.Add("X-Test-Client-IP", ip ?? NewIp());
        if (accessToken is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return Client.SendAsync(request);
    }

    protected static string AccessOf(JsonElement session) => session.GetProperty("accessToken").GetString()!;

    protected static string RefreshOf(JsonElement session) => session.GetProperty("refreshToken").GetString()!;

    /// <summary>Body APIResponse { statusCode, message, content, error }: kiểm tra statusCode khớp HTTP rồi trả content (thành công) hoặc error (lỗi).</summary>
    protected static async Task<JsonElement> Json(HttpResponseMessage res)
    {
        var root = await Envelope(res);
        return root.GetProperty("error").ValueKind == JsonValueKind.Null ? root.GetProperty("content") : root.GetProperty("error");
    }

    /// <summary>Toàn bộ APIResponse, đã kiểm tra đủ 4 trường và statusCode trùng mã HTTP.</summary>
    protected static async Task<JsonElement> Envelope(HttpResponseMessage res)
    {
        var text = await res.Content.ReadAsStringAsync();
        var root = JsonDocument.Parse(text).RootElement;
        Assert.True(root.TryGetProperty("statusCode", out var statusCode) && root.TryGetProperty("message", out _)
            && root.TryGetProperty("error", out _) && root.TryGetProperty("content", out _), $"Not an APIResponse: {text}");
        Assert.Equal((int)res.StatusCode, statusCode.GetInt32());
        return root;
    }

    /// <summary>APIResponse.message (thông báo lỗi hoặc thành công).</summary>
    protected static async Task<string> MessageOf(HttpResponseMessage res) => (await Envelope(res)).GetProperty("message").GetString()!;

    /// <summary>Kiểm tra lỗi theo quy ước APIResponse; trả về error { code, errors?, retryAfterSeconds? }.</summary>
    protected static async Task<JsonElement> AssertError(HttpResponseMessage res, HttpStatusCode status, string code)
    {
        var body = await Envelope(res);
        Assert.True(res.StatusCode == status, $"Expected {(int)status} {code}, got {(int)res.StatusCode}: {body}");
        Assert.Equal(JsonValueKind.Null, body.GetProperty("content").ValueKind);
        Assert.Equal(code, body.GetProperty("error").GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("message").GetString()));
        return body.GetProperty("error");
    }

    // ---------- Dãy trọ, phòng (dùng chung cho test đăng tin, duyệt tin, tìm kiếm) ----------

    protected const string LandlordProperties = "/api/landlord/properties";

    protected const string Description =
        "Phòng rộng rãi, thoáng mát, có cửa sổ lớn, gần chợ và trường đại học, an ninh tốt, giờ giấc tự do.";

    protected static object PropertyBody(int wardId, double latitude = 10.7726, long electricity = 3_500, string? curfew = "23:00") => new
    {
        name = "Nhà trọ Hoa Sen",
        addressLine = "12 Lý Thường Kiệt",
        wardId,
        latitude,
        longitude = 106.6576,
        electricityPrice = electricity,
        waterPrice = 100_000,
        waterBillingType = "PerPerson",
        internetFee = 100_000,
        internetBillingType = "PerRoom",
        trashFee = 20_000,
        trashBillingType = "PerRoom",
        parkingFee = 0,
        parkingBillingType = "PerPerson",
        curfewTime = curfew,
        sharedWithLandlord = false,
        allowPets = true,
    };

    private static int _roomCodeSeq;

    /// <summary>Mã phòng không trùng trong dãy (BR-12): mặc định mỗi lần gọi một mã mới, truyền roomCode để thử mã cụ thể.</summary>
    protected static object RoomBody(string description = Description, int images = 3, long rent = 2_500_000, long deposit = 2_500_000,
        string? status = null, int[]? amenityIds = null, string? roomCode = null) => new
    {
        title = "Phòng trọ 20m² gần Bách khoa",
        roomCode = roomCode ?? $"A{Interlocked.Increment(ref _roomCodeSeq)}",
        roomType = "BoardingRoom",
        areaM2 = 20.5m,
        floor = 1,
        maxOccupants = 2,
        genderRestriction = "Any",
        monthlyRent = rent,
        deposit,
        description,
        images = Enumerable.Range(0, images).Select(i => new { publicId = $"room/p{i}", url = $"https://res.cloudinary.com/demo/image/upload/p{i}.jpg" }),
        amenityIds = amenityIds ?? [],
        status,
    };

    protected async Task<string> Landlord() => AccessOf(await CreateVerifiedAccount(NewEmail(), NewPhone(), "Landlord"));

    protected async Task<string> CreateProperty(string token, int wardId)
    {
        var res = await Post(LandlordProperties, PropertyBody(wardId), accessToken: token);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await Json(res)).GetProperty("id").GetString()!;
    }

    protected async Task<string> CreateRoom(string token, string propertyId)
    {
        var res = await Post($"{LandlordProperties}/{propertyId}/rooms", RoomBody(), accessToken: token);
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        return (await Json(res)).GetProperty("id").GetString()!;
    }

    protected Task Approve(string roomId) =>
        Api.ExecuteAsync("update rooms set approval_status = 'Approved', reviewed_at = now() where id = @id", ("id", Guid.Parse(roomId)));

    protected Task<string?> ApprovalOf(string roomId) =>
        Api.ScalarAsync<string>("select approval_status from rooms where id = @id", ("id", Guid.Parse(roomId)));

    protected Task<string?> StatusOf(Guid roomId) => Api.ScalarAsync<string>("select status from rooms where id = @id", ("id", roomId));

    protected Task CreateActiveTenancy(string roomId) => Api.ExecuteAsync("""
        insert into tenancies (room_id, landlord_id, created_by_id, display_name, start_date, monthly_rent, billing_day)
        select r.id, p.landlord_id, p.landlord_id, 'Phòng A101', current_date, 2500000, 5
        from rooms r join properties p on p.id = r.property_id where r.id = @id
        """, ("id", Guid.Parse(roomId)));

    /// <summary>Mỗi test một tỉnh và một xã/phường riêng (bảng wards của database test trống).</summary>
    protected async Task<(int WardId, string Province)> CreateWard()
    {
        var wardId = Random.Shared.Next(100_000, 900_000);
        var province = "P" + wardId;
        await Api.ExecuteAsync("""
            insert into wards (id, code, name, kind, province_code, province_name, province_kind)
            values (@w, @c, 'Phường Thử', 'Ward', @p, 'Tỉnh Thử ' || @p, 'Province')
            """, ("w", wardId), ("c", "L" + wardId), ("p", province));
        return (wardId, province);
    }

    /// <summary>Tài khoản Admin: đăng ký như người thuê rồi đổi vai trò, đăng nhập lại để token mang vai trò Admin.</summary>
    protected async Task<string> CreateAdmin()
    {
        var email = NewEmail();
        await CreateVerifiedAccount(email);
        await Api.ExecuteAsync("update users set role = 'Admin' where email = @e", ("e", email));
        var login = await Post("/api/auth/login", new { account = email, password = GoodPassword });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return AccessOf(await Json(login));
    }
}
