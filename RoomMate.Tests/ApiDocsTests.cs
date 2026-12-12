using System.Net;
using System.Text.Json;
using RoomMate.Tests.Infrastructure;

namespace RoomMate.Tests;

/// <summary>Trang Swagger UI (/swagger) và tài liệu /openapi/v1.json, chỉ có ở môi trường Development.</summary>
public sealed class ApiDocsTests(ApiFactory api) : ApiTestBase(api)
{
    [Fact]
    public async Task Swagger_ui_is_served_and_reads_the_openapi_document()
    {
        var res = await Client.GetAsync("/swagger/index.html");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("swagger-ui", await res.Content.ReadAsStringAsync());

        var config = await Client.GetStringAsync("/swagger/index.js");
        Assert.Contains("/openapi/v1.json", config);
    }

    [Fact]
    public async Task OpenApi_document_marks_bearer_auth_only_on_protected_endpoints()
    {
        using var doc = JsonDocument.Parse(await Client.GetStringAsync("/openapi/v1.json"));
        var scheme = doc.RootElement.GetProperty("components").GetProperty("securitySchemes").GetProperty("Bearer");
        Assert.Equal(("http", "bearer", "JWT"),
            (scheme.GetProperty("type").GetString(), scheme.GetProperty("scheme").GetString(), scheme.GetProperty("bearerFormat").GetString()));

        var paths = doc.RootElement.GetProperty("paths");
        var profile = paths.GetProperty("/api/users/me").GetProperty("get").GetProperty("security");
        Assert.True(profile[0].TryGetProperty("Bearer", out _));
        Assert.False(paths.GetProperty("/api/auth/login").GetProperty("post").TryGetProperty("security", out _));
        Assert.False(paths.GetProperty("/api/rooms").GetProperty("get").TryGetProperty("security", out _));
    }
}
