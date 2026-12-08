using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using RoomMate.Application.Services;
using RoomMate.Domain.Settings;
using RoomMate.Tests.Infrastructure;

namespace RoomMate.Tests;

/// <summary>NFR-09: chữ ký tải ảnh thẳng lên Cloudinary (signed upload), BR-12 (JPG/PNG/WEBP, 5 MB).</summary>
public sealed class UploadTests(ApiFactory api) : ApiTestBase(api)
{
    private const string Url = "/api/uploads/signature";

    [Fact]
    public async Task Signature_locks_folder_formats_and_size_and_matches_cloudinary_rules()
    {
        var session = await CreateVerifiedAccount(NewEmail());
        var userId = session.GetProperty("user").GetProperty("id").GetGuid();

        var res = await Post(Url, new { purpose = "avatar" }, accessToken: AccessOf(session));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await Json(res);

        Assert.Equal("Avatar", body.GetProperty("purpose").GetString());
        Assert.Equal($"https://api.cloudinary.com/v1_1/{TestCloudinary.CloudName}/image/upload", body.GetProperty("uploadUrl").GetString());
        Assert.Equal(TestCloudinary.CloudName, body.GetProperty("cloudName").GetString());
        Assert.Equal(TestCloudinary.ApiKey, body.GetProperty("apiKey").GetString());
        Assert.Equal($"roommate/avatars/{userId:N}", body.GetProperty("folder").GetString());
        Assert.Equal("jpg,png,webp", body.GetProperty("allowedFormats").GetString());
        Assert.Equal("c_limit,h_800,w_800", body.GetProperty("transformation").GetString());
        Assert.Equal(800, body.GetProperty("maxDimension").GetInt32());
        Assert.Equal(5 * 1024 * 1024, body.GetProperty("maxBytes").GetInt32());

        // Không bao giờ trả API secret cho client.
        Assert.DoesNotContain(TestCloudinary.ApiSecret, body.GetRawText());

        // Thời điểm ký theo đồng hồ máy chủ; Cloudinary nhận chữ ký trong 1 giờ.
        var timestamp = body.GetProperty("timestamp").GetInt64();
        Assert.Equal(Api.Time.GetUtcNow().ToUnixTimeSeconds(), timestamp);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(timestamp).AddHours(1).UtcDateTime, body.GetProperty("expiresAt").GetDateTime().ToUniversalTime());

        // Chữ ký đúng quy tắc Cloudinary: tham số xếp theo tên, nối bằng &, thêm secret, SHA-1 (hex chữ thường).
        var expected = Sha1Hex(
            $"allowed_formats=jpg,png,webp&folder=roommate/avatars/{userId:N}&timestamp={timestamp}&transformation=c_limit,h_800,w_800"
            + TestCloudinary.ApiSecret);
        Assert.Equal(expected, body.GetProperty("signature").GetString());
    }

    [Fact]
    public void Sign_matches_the_cloudinary_documentation_example()
    {
        // Ví dụ trong tài liệu Cloudinary (Authentication signatures): eager=w_400,h_300,c_pad|w_260,h_200,c_crop, public_id=sample_image,
        // timestamp=1315060510, secret abcd → bfd09f95f331f558cbd1320e67aa8d488770583e.
        var signature = UploadService.Sign(new Dictionary<string, string>
        {
            ["timestamp"] = "1315060510",
            ["public_id"] = "sample_image",
            ["eager"] = "w_400,h_300,c_pad|w_260,h_200,c_crop",
        }, "abcd");
        Assert.Equal("bfd09f95f331f558cbd1320e67aa8d488770583e", signature);
    }

    [Fact]
    public async Task Each_purpose_has_its_own_folder_and_allowed_roles()
    {
        var tenant = await CreateVerifiedAccount(NewEmail());
        var tenantToken = AccessOf(tenant);
        var tenantId = tenant.GetProperty("user").GetProperty("id").GetGuid();
        var landlordSession = await CreateVerifiedAccount(NewEmail(), NewPhone(), "Landlord");
        var landlord = AccessOf(landlordSession);
        var landlordId = landlordSession.GetProperty("user").GetProperty("id").GetGuid();

        // BR-12: ảnh phòng chỉ Chủ trọ tải, thu nhỏ còn tối đa 1.600 px (NFR-09).
        var room = await Json(await Post(Url, new { purpose = "Room" }, accessToken: landlord));
        Assert.Equal($"roommate/rooms/{landlordId:N}", room.GetProperty("folder").GetString());
        Assert.Equal("c_limit,h_1600,w_1600", room.GetProperty("transformation").GetString());
        Assert.Equal(1600, room.GetProperty("maxDimension").GetInt32());
        await AssertError(await Post(Url, new { purpose = "Room" }, accessToken: tenantToken), HttpStatusCode.Forbidden, "FORBIDDEN");

        // Ảnh chat: cả hai bên của cuộc trò chuyện.
        Assert.Equal($"roommate/chat/{tenantId:N}", (await Json(await Post(Url, new { purpose = "Chat" }, accessToken: tenantToken))).GetProperty("folder").GetString());
        Assert.Equal($"roommate/chat/{landlordId:N}", (await Json(await Post(Url, new { purpose = "Chat" }, accessToken: landlord))).GetProperty("folder").GetString());

        // Ảnh đồng hồ: Người thuê và Chủ trọ; chứng từ chuyển khoản: chỉ Người thuê.
        Assert.Equal($"roommate/meters/{tenantId:N}", (await Json(await Post(Url, new { purpose = "Meter" }, accessToken: tenantToken))).GetProperty("folder").GetString());
        Assert.Equal(HttpStatusCode.OK, (await Post(Url, new { purpose = "Meter" }, accessToken: landlord)).StatusCode);
        Assert.Equal($"roommate/payments/{tenantId:N}", (await Json(await Post(Url, new { purpose = "PaymentProof" }, accessToken: tenantToken))).GetProperty("folder").GetString());
        await AssertError(await Post(Url, new { purpose = "PaymentProof" }, accessToken: landlord), HttpStatusCode.Forbidden, "FORBIDDEN");

        // Ảnh đại diện: mọi tài khoản, kể cả Admin.
        Assert.Equal(HttpStatusCode.OK, (await Post(Url, new { purpose = "Avatar" }, accessToken: landlord)).StatusCode);
        var admin = await CreateAdmin();
        Assert.Equal(HttpStatusCode.OK, (await Post(Url, new { purpose = "Avatar" }, accessToken: admin)).StatusCode);
        await AssertError(await Post(Url, new { purpose = "Chat" }, accessToken: admin), HttpStatusCode.Forbidden, "FORBIDDEN");
    }

    [Fact]
    public async Task Rejects_guests_and_unknown_purposes()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(Url, new { purpose = "Avatar" })).StatusCode);

        var token = AccessOf(await CreateVerifiedAccount(NewEmail()));
        foreach (var body in new object[] { new { purpose = "Banner" }, new { purpose = "" }, new { } })
        {
            var error = await AssertError(await Post(Url, body, accessToken: token), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
            Assert.True(error.GetProperty("errors").TryGetProperty("purpose", out _));
        }
    }

    [Fact]
    public async Task Reports_unavailable_when_cloudinary_is_not_configured()
    {
        var token = AccessOf(await CreateVerifiedAccount(NewEmail()));
        await using var unconfigured = Api.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.PostConfigure<CloudinarySettings>(o => o.ApiSecret = "")));
        using var client = unconfigured.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, Url) { Content = JsonContent(new { purpose = "Avatar" }) };
        request.Headers.Authorization = new("Bearer", token);
        await AssertError(await client.SendAsync(request), HttpStatusCode.ServiceUnavailable, "UPLOAD_UNAVAILABLE");
    }

    private static StringContent JsonContent(object body) =>
        new(JsonSerializer.Serialize(body), System.Text.Encoding.UTF8, "application/json");

    private static string Sha1Hex(string value) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(value)));
}
