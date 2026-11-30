using System.Net;
using System.Text.Json;
using RoomMate.Tests.Infrastructure;

namespace RoomMate.Tests;

/// <summary>FR-LIST-08: thống kê từng phòng cho chủ trọ trong 7 và 30 ngày gần nhất.</summary>
public sealed class RoomStatsTests(ApiFactory api) : ApiTestBase(api)
{
    [Fact]
    public async Task Counts_views_phone_reveals_saves_chats_and_appointments_per_window()
    {
        var landlord = await Landlord();
        var propertyId = await CreateProperty(landlord, (await CreateWard()).WardId);
        var room = await ApprovedRoom(landlord, propertyId);
        var otherRoom = await ApprovedRoom(landlord, propertyId);
        var (t1, t1Id) = await TenantAccount();
        var (t2, t2Id) = await TenantAccount();
        var (_, t3Id) = await TenantAccount();
        var (_, goneId) = await TenantAccount();
        var landlordId = await Api.ScalarAsync<Guid>("select landlord_id from properties where id = @id", ("id", Guid.Parse(propertyId)));
        var now = Api.Time.GetUtcNow().UtcDateTime;

        // Hôm nay, qua API thật.
        await View(room, token: t1);
        await View(room, token: t1);              // BR-26: cùng người trong 24 giờ chỉ tính 1
        await View(room, token: t2);
        await View(room, device: "device-guest-1"); // Khách tính theo thiết bị
        await View(room, token: landlord);        // chủ trọ xem tin của mình không tính
        await Post($"/api/rooms/{room}/phone", null, accessToken: t1);
        await Post($"/api/rooms/{room}/phone", null, accessToken: t1); // BR-25: mỗi lần bấm đều tính
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Put, $"/api/users/me/saved-rooms/{room}", null, t1)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Put, $"/api/users/me/saved-rooms/{room}", null, t2)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Delete, $"/api/users/me/saved-rooms/{room}", null, t2)).StatusCode); // bỏ lưu thì không còn tính
        Assert.Equal(HttpStatusCode.Created, (await Post($"/api/rooms/{room}/conversations", null, accessToken: t1)).StatusCode);
        await Appointment(room, t1Id, landlordId, now, "Pending");

        // Hoạt động trên phòng khác không được cộng vào.
        await View(otherRoom, token: t2);
        await Post($"/api/rooms/{otherRoom}/conversations", null, accessToken: t2);

        // Lượt lưu của tài khoản đã xóa không còn tính.
        await Favorite(room, goneId, now.AddDays(-2));
        await Api.ExecuteAsync("update users set deleted_at = now() where id = @id", ("id", goneId));

        // Gần sát mốc 7 ngày (vẫn trong 7 ngày).
        await Event(room, "u:edge", "View", now.AddDays(-7).AddMinutes(1));
        // 10 ngày trước: chỉ trong 30 ngày.
        await Event(room, "u:old", "View", now.AddDays(-10));
        await Event(room, "u:old", "PhoneReveal", now.AddDays(-10));
        await Favorite(room, t2Id, now.AddDays(-10));
        await Conversation(room, t2Id, landlordId, now.AddDays(-10));
        await Appointment(room, t2Id, landlordId, now.AddDays(-10), "Completed");
        // Đúng mốc 7 ngày: thuộc cửa sổ 30 ngày, không thuộc 7 ngày.
        await Event(room, "u:boundary", "View", now.AddDays(-7));
        // 40 ngày trước: ngoài cả hai cửa sổ, nhưng lượt lưu vẫn còn trong tổng.
        await Event(room, "u:older", "View", now.AddDays(-40));
        await Favorite(room, t3Id, now.AddDays(-40));
        await Conversation(room, t3Id, landlordId, now.AddDays(-40));
        await Appointment(room, t3Id, landlordId, now.AddDays(-40), "Completed");

        var stats = await Stats(room, landlord);
        Assert.Equal(room, stats.GetProperty("roomId").GetString());
        Assert.Equal((4, 2, 1, 1, 1), Period(stats, "last7Days"));
        Assert.Equal((6, 3, 2, 2, 2), Period(stats, "last30Days"));
        Assert.Equal(3, stats.GetProperty("totalSaves").GetInt32());

        // Phòng kia chỉ có hoạt động của nó.
        Assert.Equal((1, 0, 0, 1, 0), Period(await Stats(otherRoom, landlord), "last7Days"));
    }

    [Fact]
    public async Task Only_the_owning_landlord_sees_stats_of_an_existing_room()
    {
        var landlord = await Landlord();
        var propertyId = await CreateProperty(landlord, (await CreateWard()).WardId);
        var room = await CreateRoom(landlord, propertyId); // bản nháp chưa duyệt vẫn xem được (toàn số 0)

        var empty = await Stats(room, landlord);
        Assert.Equal((0, 0, 0, 0, 0), Period(empty, "last7Days"));
        Assert.Equal((0, 0, 0, 0, 0), Period(empty, "last30Days"));
        Assert.Equal(0, empty.GetProperty("totalSaves").GetInt32());

        var url = $"/api/landlord/rooms/{room}/stats";
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, url, null, (await TenantAccount()).Token)).StatusCode);
        await AssertError(await Send(HttpMethod.Get, url, null, await Landlord()), HttpStatusCode.NotFound, "ROOM_NOT_FOUND");
        await AssertError(await Send(HttpMethod.Get, $"/api/landlord/rooms/{Guid.NewGuid()}/stats", null, landlord), HttpStatusCode.NotFound, "ROOM_NOT_FOUND");

        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Delete, $"/api/landlord/rooms/{room}", null, landlord)).StatusCode);
        await AssertError(await Send(HttpMethod.Get, url, null, landlord), HttpStatusCode.NotFound, "ROOM_NOT_FOUND");
    }

    // ---------- Helpers ----------

    private async Task<JsonElement> Stats(string roomId, string token)
    {
        var res = await Send(HttpMethod.Get, $"/api/landlord/rooms/{roomId}/stats", null, token);
        var body = await Json(res);
        Assert.True(res.StatusCode == HttpStatusCode.OK, body.ToString());
        return body;
    }

    private static (int Views, int PhoneReveals, int Saves, int Chats, int Appointments) Period(JsonElement stats, string name)
    {
        var p = stats.GetProperty(name);
        return (p.GetProperty("views").GetInt32(), p.GetProperty("phoneReveals").GetInt32(), p.GetProperty("saves").GetInt32(),
            p.GetProperty("chats").GetInt32(), p.GetProperty("appointments").GetInt32());
    }

    private async Task<(string Token, Guid Id)> TenantAccount()
    {
        var session = await CreateVerifiedAccount(NewEmail());
        return (AccessOf(session), Guid.Parse(session.GetProperty("user").GetProperty("id").GetString()!));
    }

    private async Task<string> ApprovedRoom(string landlord, string propertyId)
    {
        var id = await CreateRoom(landlord, propertyId);
        await Approve(id);
        return id;
    }

    private async Task View(string roomId, string? device = null, string? token = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"/api/rooms/{roomId}");
        if (device is not null) request.Headers.Add("X-Device-Id", device);
        if (token is not null) request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(request)).StatusCode);
    }

    private Task Event(string roomId, string viewer, string type, DateTime at) => Api.ExecuteAsync(
        "insert into room_events (room_id, viewer_key, event_type, created_at) values (@r, @v, @t, @at)",
        ("r", Guid.Parse(roomId)), ("v", viewer), ("t", type), ("at", at));

    private Task Favorite(string roomId, Guid userId, DateTime at) => Api.ExecuteAsync(
        "insert into favorites (user_id, room_id, created_at) values (@u, @r, @at)", ("u", userId), ("r", Guid.Parse(roomId)), ("at", at));

    private Task Conversation(string roomId, Guid tenantId, Guid landlordId, DateTime at) => Api.ExecuteAsync("""
        insert into conversations (type, room_id, user_a_id, user_b_id, last_message_at, created_at, updated_at)
        values ('RoomInquiry', @r, @a, @b, @at, @at, @at)
        """, ("r", Guid.Parse(roomId)), ("a", tenantId), ("b", landlordId), ("at", at));

    private Task Appointment(string roomId, Guid tenantId, Guid landlordId, DateTime at, string status) => Api.ExecuteAsync("""
        insert into appointments (room_id, tenant_id, landlord_id, scheduled_at, status, created_at, updated_at)
        values (@r, @t, @l, @at + interval '1 day', @s, @at, @at)
        """, ("r", Guid.Parse(roomId)), ("t", tenantId), ("l", landlordId), ("at", at), ("s", status));
}
