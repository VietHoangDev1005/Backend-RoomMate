using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using RoomMate.Tests.Infrastructure;

namespace RoomMate.Tests;

/// <summary>FR-CHAT-01 đến FR-CHAT-04, BR-30, BR-31, BR-36.</summary>
public sealed class ChatTests(ApiFactory api) : ApiTestBase(api)
{
    [Fact]
    public async Task Tenants_start_one_conversation_per_room_with_a_room_card()
    {
        var s = await Setup();
        Assert.Equal(HttpStatusCode.Forbidden, (await Post($"/api/rooms/{s.Room}/conversations", null, accessToken: s.Landlord)).StatusCode);

        var created = await Post($"/api/rooms/{s.Room}/conversations", null, accessToken: s.Tenant);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var conversation = await Json(created);
        Assert.Equal("RoomInquiry", conversation.GetProperty("type").GetString());
        Assert.Equal(s.Room, conversation.GetProperty("room").GetProperty("id").GetString());
        Assert.Equal("RoomCard", conversation.GetProperty("lastMessage").GetProperty("type").GetString());

        // BR-30: chat lại từ cùng tin mở hội thoại cũ.
        var again = await Post($"/api/rooms/{s.Room}/conversations", null, accessToken: s.Tenant);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(conversation.GetProperty("id").GetString(), (await Json(again)).GetProperty("id").GetString());

        var landlordList = await Json(await Send(HttpMethod.Get, "/api/conversations", null, s.Landlord));
        Assert.Contains(landlordList.EnumerateArray(), c => c.GetProperty("id").GetString() == conversation.GetProperty("id").GetString());

        var hidden = await CreateRoom(s.Landlord, s.PropertyId);
        await AssertError(await Post($"/api/rooms/{hidden}/conversations", null, accessToken: s.Tenant), HttpStatusCode.NotFound, "ROOM_NOT_FOUND");
    }

    [Fact]
    public async Task Messages_unread_counts_and_read_receipts()
    {
        var s = await Setup();
        var id = await Start(s);
        var sent = await Json(await Post($"/api/conversations/{id}/messages", new { content = "Phòng còn trống không ạ?" }, accessToken: s.Tenant));
        Assert.Equal("Text", sent.GetProperty("type").GetString());
        var photo = await Json(await Post($"/api/conversations/{id}/messages",
            new { imageUrls = new[] { "https://res.cloudinary.com/demo/image/upload/a.jpg" } }, accessToken: s.Tenant));
        Assert.Equal("Image", photo.GetProperty("type").GetString());

        var landlordView = await Json(await Send(HttpMethod.Get, $"/api/conversations/{id}", null, s.Landlord));
        Assert.Equal(2, landlordView.GetProperty("unreadCount").GetInt32());
        Assert.Equal(0, (await Json(await Send(HttpMethod.Get, $"/api/conversations/{id}", null, s.Tenant))).GetProperty("unreadCount").GetInt32());

        var lastId = photo.GetProperty("id").GetInt64();
        var read = await Json(await Post($"/api/conversations/{id}/read", new { lastMessageId = lastId }, accessToken: s.Landlord));
        Assert.Equal(0, read.GetProperty("unreadCount").GetInt32());
        Assert.Equal(lastId, (await Json(await Send(HttpMethod.Get, $"/api/conversations/{id}", null, s.Tenant))).GetProperty("otherLastReadMessageId").GetInt64());

        // Không lùi mốc đã xem; tin của hội thoại khác bị từ chối.
        await Post($"/api/conversations/{id}/read", new { lastMessageId = sent.GetProperty("id").GetInt64() }, accessToken: s.Landlord);
        Assert.Equal(lastId, (await Json(await Send(HttpMethod.Get, $"/api/conversations/{id}", null, s.Landlord))).GetProperty("myLastReadMessageId").GetInt64());
        await AssertError(await Post($"/api/conversations/{id}/read", new { lastMessageId = 0 }, accessToken: s.Landlord), HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        // Phân trang: mới nhất trước.
        var page = await Json(await Send(HttpMethod.Get, $"/api/conversations/{id}/messages?limit=2", null, s.Tenant));
        Assert.Equal(lastId, page.GetProperty("items")[0].GetProperty("id").GetInt64());
        var older = await Json(await Send(HttpMethod.Get, $"/api/conversations/{id}/messages?limit=2&before={page.GetProperty("nextBefore").GetInt64()}", null, s.Tenant));
        Assert.Equal("RoomCard", Assert.Single(older.GetProperty("items").EnumerateArray()).GetProperty("type").GetString());
    }

    [Fact]
    public async Task Messages_are_validated_and_private()
    {
        var s = await Setup();
        var id = await Start(s);
        foreach (var body in new object[]
                 {
                     new { content = "  " }, new { content = new string('a', 2001) },
                     new { imageUrls = Enumerable.Range(0, 6).Select(i => $"https://x.com/{i}.jpg").ToArray() },
                     new { imageUrls = new[] { "http://x.com/a.jpg" } }, new { imageUrls = new[] { "https://x.com/a.gif" } },
                 })
            await AssertError(await Post($"/api/conversations/{id}/messages", body, accessToken: s.Tenant), HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        var outsider = AccessOf(await CreateVerifiedAccount(NewEmail()));
        await AssertError(await Post($"/api/conversations/{id}/messages", new { content = "Xin chào" }, accessToken: outsider), HttpStatusCode.NotFound, "CONVERSATION_NOT_FOUND");
        await AssertError(await Send(HttpMethod.Get, $"/api/conversations/{id}/messages", null, outsider), HttpStatusCode.NotFound, "CONVERSATION_NOT_FOUND");
    }

    [Fact]
    public async Task New_messages_arrive_in_real_time_and_push_only_when_the_app_is_closed()
    {
        var s = await Setup();
        var id = await Start(s);
        var device = "fcm-chat-" + Guid.NewGuid().ToString("N");
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Put, "/api/users/me/push-token",
            new { refreshToken = RefreshOf(s.LandlordSession), fcmToken = device, platform = "Android" }, s.Landlord)).StatusCode);

        // Chủ trọ chưa mở app: nhận thông báo đẩy, không lưu vào trung tâm thông báo.
        await Post($"/api/conversations/{id}/messages", new { content = "Lúc mở app chưa?" }, accessToken: s.Tenant);
        var push = await Api.Push.WaitForAsync(device, "NewMessage");
        Assert.NotNull(push);
        Assert.Equal(("Test User", "Lúc mở app chưa?"), (push.Title, push.Body));
        Assert.Equal(id, push.Data["conversationId"]);
        Assert.Equal(0, await Api.ScalarAsync<long>("select count(*) from notifications where type = 'NewMessage'"));

        // Chủ trọ đang mở app: nhận sự kiện "message", không đẩy; người thuê nhận "read" khi chủ trọ xem.
        var message = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        var receipt = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var landlordConnection = Connect(s.Landlord);
        await using var tenantConnection = Connect(s.Tenant);
        landlordConnection.On<JsonElement>("message", m => message.TrySetResult(m));
        tenantConnection.On<JsonElement>("read", r => receipt.TrySetResult(r));
        await landlordConnection.StartAsync();
        await tenantConnection.StartAsync();

        var pushesBefore = Api.Push.Sent.Count(x => x.Token == device);
        var sent = await Json(await Post($"/api/conversations/{id}/messages", new { content = "Đang online" }, accessToken: s.Tenant));
        var live = await message.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("Đang online", live.GetProperty("content").GetString());

        await Post($"/api/conversations/{id}/read", new { lastMessageId = sent.GetProperty("id").GetInt64() }, accessToken: s.Landlord);
        var seen = await receipt.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(sent.GetProperty("id").GetInt64(), seen.GetProperty("lastReadMessageId").GetInt64());

        await Task.Delay(500);
        Assert.Equal(pushesBefore, Api.Push.Sent.Count(x => x.Token == device));
    }

    [Fact]
    public async Task Blocked_users_cannot_message_the_blocker()
    {
        var s = await Setup();
        var id = await Start(s);
        Assert.Equal(HttpStatusCode.OK, (await Post($"/api/users/{s.TenantId}/block", null, accessToken: s.Landlord)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post($"/api/users/{s.TenantId}/block", null, accessToken: s.Landlord)).StatusCode);

        await AssertError(await Post($"/api/conversations/{id}/messages", new { content = "Alo" }, accessToken: s.Tenant), HttpStatusCode.Forbidden, "BLOCKED_BY_USER");
        Assert.True((await Json(await Send(HttpMethod.Get, $"/api/conversations/{id}", null, s.Tenant))).GetProperty("blockedMe").GetBoolean());
        Assert.True((await Json(await Send(HttpMethod.Get, $"/api/conversations/{id}", null, s.Landlord))).GetProperty("iBlocked").GetBoolean());
        // Người chặn vẫn gửi được.
        Assert.Equal(HttpStatusCode.Created, (await Post($"/api/conversations/{id}/messages", new { content = "Phòng đã cho thuê" }, accessToken: s.Landlord)).StatusCode);
        Assert.Single((await Json(await Send(HttpMethod.Get, "/api/users/me/blocks", null, s.Landlord))).EnumerateArray());

        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Delete, $"/api/users/{s.TenantId}/block", null, s.Landlord)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Post($"/api/conversations/{id}/messages", new { content = "Alo" }, accessToken: s.Tenant)).StatusCode);
        await AssertError(await Post($"/api/users/{s.TenantId}/block", null, accessToken: s.Tenant), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        await AssertError(await Post($"/api/users/{Guid.NewGuid()}/block", null, accessToken: s.Tenant), HttpStatusCode.NotFound, "USER_NOT_FOUND");
    }

    [Fact]
    public async Task Conversations_messages_and_users_can_be_reported_once_while_open()
    {
        var s = await Setup();
        var id = await Start(s);
        var message = await Json(await Post($"/api/conversations/{id}/messages", new { content = "Chuyển cọc trước nhé" }, accessToken: s.Landlord));

        var report = await Post("/api/reports", new { targetType = "conversation", targetId = id, reason = "FakeOrScam", description = "Đòi cọc trước" }, accessToken: s.Tenant);
        Assert.Equal(HttpStatusCode.Created, report.StatusCode);
        Assert.Equal(("Conversation", "Open"), ((await Json(report)).GetProperty("targetType").GetString(), (await Json(report)).GetProperty("status").GetString()));
        await AssertError(await Post("/api/reports", new { targetType = "Conversation", targetId = id, reason = "Other" }, accessToken: s.Tenant),
            HttpStatusCode.Conflict, "REPORT_EXISTS");

        Assert.Equal(HttpStatusCode.Created, (await Post("/api/reports",
            new { targetType = "Message", targetId = message.GetProperty("id").GetInt64().ToString(), reason = "FakeOrScam" }, accessToken: s.Tenant)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Post("/api/reports", new { targetType = "User", targetId = s.LandlordId.ToString(), reason = "Inappropriate" },
            accessToken: s.Tenant)).StatusCode);

        var outsider = AccessOf(await CreateVerifiedAccount(NewEmail()));
        await AssertError(await Post("/api/reports", new { targetType = "Conversation", targetId = id, reason = "Other" }, accessToken: outsider),
            HttpStatusCode.NotFound, "REPORT_TARGET_NOT_FOUND");
        await AssertError(await Post("/api/reports", new { targetType = "Room", targetId = s.Room, reason = "Other" }, accessToken: s.Landlord),
            HttpStatusCode.NotFound, "REPORT_TARGET_NOT_FOUND");
        await AssertError(await Post("/api/reports", new { targetType = "Planet", targetId = s.Room, reason = "Other" }, accessToken: s.Tenant),
            HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        await AssertError(await Post("/api/reports", new { targetType = "User", targetId = s.TenantId.ToString(), reason = "Spam" }, accessToken: s.Tenant),
            HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    // ---------- Helpers ----------

    private sealed record Scene(string Tenant, Guid TenantId, string Landlord, JsonElement LandlordSession, Guid LandlordId, string PropertyId, string Room);

    private async Task<Scene> Setup()
    {
        var (wardId, _) = await CreateWard();
        var landlordEmail = NewEmail();
        var landlordSession = await CreateVerifiedAccount(landlordEmail, NewPhone(), "Landlord");
        var landlord = AccessOf(landlordSession);
        var propertyId = await CreateProperty(landlord, wardId);
        var room = await CreateRoom(landlord, propertyId);
        await Approve(room);
        var tenantEmail = NewEmail();
        var tenant = AccessOf(await CreateVerifiedAccount(tenantEmail));
        return new Scene(tenant, await UserId(tenantEmail), landlord, landlordSession, await UserId(landlordEmail), propertyId, room);
    }

    private Task<Guid> UserId(string email) => Api.ScalarAsync<Guid>("select id from users where email = @e", ("e", email));

    private async Task<string> Start(Scene s) =>
        (await Json(await Post($"/api/rooms/{s.Room}/conversations", null, accessToken: s.Tenant))).GetProperty("id").GetString()!;

    private HubConnection Connect(string token) => new HubConnectionBuilder()
        .WithUrl(new Uri(Api.Server.BaseAddress, "hubs/realtime"), o =>
        {
            o.HttpMessageHandlerFactory = _ => Api.Server.CreateHandler();
            o.Transports = HttpTransportType.LongPolling;
            o.AccessTokenProvider = () => Task.FromResult<string?>(token);
        })
        .Build();
}
