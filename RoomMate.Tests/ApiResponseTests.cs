using System.Net;
using System.Text;
using System.Text.Json;
using RoomMate.Tests.Infrastructure;

namespace RoomMate.Tests;

/// <summary>Quy ước response cho FE: mọi API trả APIResponse { statusCode, message, content, error }.</summary>
public sealed class ApiResponseTests(ApiFactory api) : ApiTestBase(api)
{
    [Fact]
    public async Task Success_wraps_the_data_in_content_with_no_error()
    {
        var body = await Envelope(await Client.GetAsync("/api/locations/provinces"));
        Assert.Equal((200, "Success"), (body.GetProperty("statusCode").GetInt32(), body.GetProperty("message").GetString()));
        Assert.Equal(JsonValueKind.Array, body.GetProperty("content").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("error").ValueKind);
    }

    [Fact]
    public async Task Created_and_no_content_results_keep_the_same_shape()
    {
        var res = await Register(Tenant(NewEmail()));
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        Assert.Equal("Created successfully", await MessageOf(res));

        // 204 đổi thành 200 với content = null để FE luôn đọc được body.
        var token = AccessOf(await CreateVerifiedAccount(NewEmail()));
        var read = await Post("/api/notifications/read-all", null, accessToken: token);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var body = await Envelope(read);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("content").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("error").ValueKind);
    }

    [Fact]
    public async Task Malformed_json_is_a_validation_error_in_the_same_shape()
    {
        var res = await Client.PostAsync("/api/auth/login", new StringContent("{ \"account\": ", Encoding.UTF8, "application/json"));
        var error = await AssertError(res, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        Assert.NotEmpty(error.GetProperty("errors").EnumerateObject());
    }
}
