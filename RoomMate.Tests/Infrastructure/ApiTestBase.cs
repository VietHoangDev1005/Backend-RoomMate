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

    protected static async Task<JsonElement> Json(HttpResponseMessage res) =>
        JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;

    protected static async Task<JsonElement> AssertError(HttpResponseMessage res, HttpStatusCode status, string code)
    {
        var body = await Json(res);
        Assert.True(res.StatusCode == status, $"Expected {(int)status} {code}, got {(int)res.StatusCode}: {body}");
        Assert.Equal(code, body.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("message").GetString()));
        return body;
    }
}
