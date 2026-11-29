using System.Net;
using System.Text.Json;
using RoomMate.Tests.Infrastructure;

namespace RoomMate.Tests;

/// <summary>FR-TEN-01 đến FR-TEN-07, BR-50 đến BR-54, BR-59.</summary>
public sealed class TenancyTests(ApiFactory api) : ApiTestBase(api)
{
    [Fact]
    public async Task Landlord_creates_a_tenancy_members_join_and_ending_frees_the_room()
    {
        var (wardId, _) = await CreateWard();
        var landlord = await Landlord();
        var room = await CreateRoom(landlord, await CreateProperty(landlord, wardId));
        await Approve(room);
        var tenantEmail = NewEmail();
        var tenant = AccessOf(await CreateVerifiedAccount(tenantEmail));

        await AssertError(await CreateTenancy(landlord, room, electricity: null), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        await AssertError(await CreateTenancy(await Landlord(), room), HttpStatusCode.NotFound, "ROOM_NOT_FOUND");
        await AssertError(await CreateTenancy(landlord, room, members: [new { fullName = "A" }, new { fullName = "B" }, new { fullName = "C" }]),
            HttpStatusCode.Conflict, "ROOM_FULL");

        // Thành viên có email: thành viên tạm kèm lời mời gộp tài khoản; không email: thành viên tạm.
        var created = await CreateTenancy(landlord, room, members: [new { fullName = "Lan", email = tenantEmail }, new { fullName = "Minh" }]);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var t = await Json(created);
        var tenancyId = t.GetProperty("id").GetString()!;
        Assert.Equal((2_500_000L, 2, true), (t.GetProperty("monthlyRent").GetInt64(), t.GetProperty("activeMembers").GetInt32(), t.GetProperty("canManage").GetBoolean()));
        Assert.Equal(6, t.GetProperty("inviteCode").GetString()!.Length);
        Assert.NotEqual(JsonValueKind.Null, t.GetProperty("conversationId").ValueKind);
        Assert.Equal("Rented", await StatusOf(Guid.Parse(room)));
        Assert.Equal(1L, await Api.ScalarAsync<long>("select count(*) from meter_readings where tenancy_id = @t and is_initial and electricity_reading = 120",
            ("t", Guid.Parse(tenancyId))));
        await AssertError(await CreateTenancy(landlord, room), HttpStatusCode.Conflict, "ROOM_HAS_TENANCY");

        // Người được mời nhận thông báo, chấp nhận thì gộp vào "Lan" và làm người đại diện.
        Assert.Equal(1L, await Api.ScalarAsync<long>(
            "select count(*) from notifications n join users u on u.id = n.user_id where u.email = @e and n.type = 'TenancyInvitation'", ("e", tenantEmail)));
        var invitation = Assert.Single((await Json(await Send(HttpMethod.Get, "/api/users/me/tenancy-invitations", null, tenant))).EnumerateArray());
        var accepted = await Json(await Post($"/api/tenancy-invitations/{invitation.GetProperty("memberId").GetString()}/accept", null, accessToken: tenant));
        Assert.Equal(2, accepted.GetProperty("activeMembers").GetInt32());
        var me = accepted.GetProperty("members").EnumerateArray().Single(m => m.GetProperty("id").GetString() == accepted.GetProperty("myMemberId").GetString());
        Assert.Equal(("Lan", true), (me.GetProperty("displayName").GetString(), me.GetProperty("isRepresentative").GetBoolean()));
        Assert.Equal(tenancyId, (await Json(await Send(HttpMethod.Get, "/api/users/me/tenancy", null, tenant))).GetProperty("id").GetString());

        // FR-TEN-07: danh sách của chủ trọ.
        var groups = await Json(await Send(HttpMethod.Get, "/api/landlord/tenancies", null, landlord));
        var item = Assert.Single(Assert.Single(groups.EnumerateArray()).GetProperty("tenancies").EnumerateArray());
        Assert.Equal((room, 2), (item.GetProperty("roomId").GetString(), item.GetProperty("activeMembers").GetInt32()));
        Assert.Equal("Lan", item.GetProperty("representative").GetProperty("displayName").GetString());
        Assert.Equal(JsonValueKind.Null, item.GetProperty("latestInvoice").ValueKind);

        // Người đại diện (không phải chủ trọ) không kết thúc được lượt thuê của phòng.
        await AssertError(await Post($"/api/tenancies/{tenancyId}/end", new { }, accessToken: tenant), HttpStatusCode.Forbidden, "FORBIDDEN");
        var ended = await Json(await Post($"/api/tenancies/{tenancyId}/end", new { }, accessToken: landlord));
        Assert.Equal(("Ended", 0), (ended.GetProperty("status").GetString(), ended.GetProperty("activeMembers").GetInt32()));
        Assert.Equal("Available", await StatusOf(Guid.Parse(room)));
        await AssertError(await Send(HttpMethod.Get, "/api/users/me/tenancy", null, tenant), HttpStatusCode.NotFound, "NO_ACTIVE_TENANCY");
        // Dữ liệu vẫn xem được, thành viên đều đã rời.
        var history = await Json(await Send(HttpMethod.Get, $"/api/tenancies/{tenancyId}", null, tenant));
        Assert.All(history.GetProperty("members").EnumerateArray(), m => Assert.Equal("Left", m.GetProperty("status").GetString()));
        await AssertError(await Post($"/api/tenancies/{tenancyId}/members", new { fullName = "X" }, accessToken: landlord), HttpStatusCode.Conflict, "TENANCY_ENDED");
    }

    [Fact]
    public async Task Self_managed_room_handles_invites_codes_representative_and_leaving()
    {
        var (a, aEmail) = await Tenant();
        var (b, bEmail) = await Tenant();
        var (c, _) = await Tenant();

        await AssertError(await Post("/api/tenancies", SelfManaged(), accessToken: await Landlord()), HttpStatusCode.Forbidden, "FORBIDDEN");
        await AssertError(await Post("/api/tenancies", new { displayName = "", billingDay = 30 }, accessToken: a), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        var t = await Json(await Post("/api/tenancies", SelfManaged(), accessToken: a));
        var id = t.GetProperty("id").GetString();
        Assert.Equal((JsonValueKind.Null, 10, true), (t.GetProperty("room").ValueKind, t.GetProperty("maxMembers").GetInt32(), t.GetProperty("canManage").GetBoolean()));
        await AssertError(await Post("/api/tenancies", SelfManaged(), accessToken: a), HttpStatusCode.Conflict, "ALREADY_IN_TENANCY");

        // Lời mời bằng email: từ chối thì mất; mời lại; trùng thì 409.
        await Post($"/api/tenancies/{id}/invitations", new { email = bEmail }, accessToken: a);
        var declined = Assert.Single((await Json(await Send(HttpMethod.Get, "/api/users/me/tenancy-invitations", null, b))).EnumerateArray());
        Assert.Equal(HttpStatusCode.OK, (await Post($"/api/tenancy-invitations/{declined.GetProperty("memberId").GetString()}/decline", null, accessToken: b)).StatusCode);
        Assert.Empty((await Json(await Send(HttpMethod.Get, "/api/users/me/tenancy-invitations", null, b))).EnumerateArray());
        await Post($"/api/tenancies/{id}/invitations", new { email = bEmail }, accessToken: a);
        await AssertError(await Post($"/api/tenancies/{id}/invitations", new { email = bEmail.ToUpperInvariant() }, accessToken: a), HttpStatusCode.Conflict, "INVITATION_EXISTS");
        await AssertError(await Post($"/api/tenancies/{id}/invitations", new { email = "x@y.vn", phone = "0901234567" }, accessToken: a),
            HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        // Mã mời: sai thì 404, đúng thì vào phòng; người không quản lý không mời được.
        await AssertError(await Post("/api/tenancies/join", new { code = "ZZZZZZ" }, accessToken: c), HttpStatusCode.NotFound, "INVITE_CODE_INVALID");
        var joined = await Json(await Post("/api/tenancies/join", new { code = t.GetProperty("inviteCode").GetString()!.ToLowerInvariant() }, accessToken: c));
        Assert.Equal((2, false, JsonValueKind.Null), (joined.GetProperty("activeMembers").GetInt32(), joined.GetProperty("canManage").GetBoolean(), joined.GetProperty("inviteCode").ValueKind));
        await AssertError(await Post($"/api/tenancies/{id}/members", new { fullName = "Khách" }, accessToken: c), HttpStatusCode.Forbidden, "NOT_TENANCY_MANAGER");

        var invitation = Assert.Single((await Json(await Send(HttpMethod.Get, "/api/users/me/tenancy-invitations", null, b))).EnumerateArray());
        await Post($"/api/tenancy-invitations/{invitation.GetProperty("memberId").GetString()}/accept", null, accessToken: b);

        // Đổi người đại diện sang C; A hết quyền quản lý rồi tự rời được.
        var members = (await Json(await Send(HttpMethod.Get, $"/api/tenancies/{id}", null, a))).GetProperty("members").EnumerateArray().ToList();
        string MemberOf(string token) => members.Single(m => m.GetProperty("userId").GetString() == UserIdOf(token)).GetProperty("id").GetString()!;
        await AssertError(await Send(HttpMethod.Put, $"/api/tenancies/{id}/representative", new { memberId = Guid.NewGuid() }, a), HttpStatusCode.NotFound, "MEMBER_NOT_FOUND");
        await AssertError(await Post($"/api/tenancies/{id}/members/{MemberOf(a)}/leave", new { }, accessToken: a), HttpStatusCode.Conflict, "TRANSFER_REPRESENTATIVE_FIRST");
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Put, $"/api/tenancies/{id}/representative", new { memberId = MemberOf(c) }, a)).StatusCode);
        var afterLeave = await Json(await Post($"/api/tenancies/{id}/members/{MemberOf(a)}/leave", new { }, accessToken: a));
        Assert.Equal(2, afterLeave.GetProperty("activeMembers").GetInt32());
        await AssertError(await Send(HttpMethod.Get, "/api/users/me/tenancy", null, a), HttpStatusCode.NotFound, "NO_ACTIVE_TENANCY");

        // BR-51: phòng tự quản tối đa 10 người.
        for (var i = 0; i < 8; i++) Assert.Equal(HttpStatusCode.OK, (await Post($"/api/tenancies/{id}/members", new { fullName = $"Bạn {i}" }, accessToken: c)).StatusCode);
        await AssertError(await Post($"/api/tenancies/{id}/members", new { fullName = "Thứ 11" }, accessToken: c), HttpStatusCode.Conflict, "ROOM_FULL");

        // Người đại diện kết thúc phòng tự quản.
        Assert.Equal("Ended", (await Json(await Post($"/api/tenancies/{id}/end", new { }, accessToken: c))).GetProperty("status").GetString());
        // Ra khỏi phòng rồi thì tạo hoặc vào phòng khác được.
        Assert.Equal(HttpStatusCode.Created, (await Post("/api/tenancies", SelfManaged(), accessToken: a)).StatusCode);
        _ = aEmail;
    }

    [Fact]
    public async Task Household_chat_is_shared_by_current_members_only()
    {
        var (a, _) = await Tenant();
        var (b, _) = await Tenant();
        var (outsider, _) = await Tenant();
        var t = await Json(await Post("/api/tenancies", SelfManaged(), accessToken: a));
        await Post("/api/tenancies/join", new { code = t.GetProperty("inviteCode").GetString() }, accessToken: b);
        var conversation = t.GetProperty("conversationId").GetString();

        var sent = await Json(await Post($"/api/conversations/{conversation}/messages", new { content = "Tối nay ai nấu cơm?" }, accessToken: a));
        var list = await Json(await Send(HttpMethod.Get, "/api/conversations", null, b));
        var household = list.EnumerateArray().Single(x => x.GetProperty("id").GetString() == conversation);
        Assert.Equal(("Household", 1, JsonValueKind.Null), (household.GetProperty("type").GetString(), household.GetProperty("unreadCount").GetInt32(),
            household.GetProperty("otherUser").ValueKind));
        Assert.Equal(2, household.GetProperty("household").GetProperty("members").GetArrayLength());

        var read = await Json(await Post($"/api/conversations/{conversation}/read", new { lastMessageId = sent.GetProperty("id").GetInt64() }, accessToken: b));
        Assert.Equal(0, read.GetProperty("unreadCount").GetInt32());
        await AssertError(await Send(HttpMethod.Get, $"/api/conversations/{conversation}/messages", null, outsider), HttpStatusCode.NotFound, "CONVERSATION_NOT_FOUND");

        // Rời phòng thì không đọc chat nhóm nữa.
        var bMember = (await Json(await Send(HttpMethod.Get, "/api/users/me/tenancy", null, b))).GetProperty("myMemberId").GetString();
        await Post($"/api/tenancies/{t.GetProperty("id").GetString()}/members/{bMember}/leave", new { }, accessToken: b);
        await AssertError(await Send(HttpMethod.Get, $"/api/conversations/{conversation}/messages", null, b), HttpStatusCode.NotFound, "CONVERSATION_NOT_FOUND");
    }

    // ---------- Helpers ----------

    private DateOnly Today() => DateOnly.FromDateTime(Api.Time.GetUtcNow().UtcDateTime.AddHours(7));

    private Task<HttpResponseMessage> CreateTenancy(string landlord, string room, int? electricity = 120, object[]? members = null) =>
        Post($"/api/landlord/rooms/{room}/tenancy", new
        {
            startDate = Today().ToString("yyyy-MM-dd"), billingDay = 5, electricityReading = electricity, members = members ?? [],
        }, accessToken: landlord);

    private object SelfManaged() => new
    {
        displayName = "Phòng 302 nhà cô Ba", addressText = "12 Lê Lợi", startDate = Today().ToString("yyyy-MM-dd"), monthlyRent = 3_000_000, billingDay = 10,
    };

    private async Task<(string Token, string Email)> Tenant()
    {
        var email = NewEmail();
        return (AccessOf(await CreateVerifiedAccount(email)), email);
    }

    /// <summary>Id người dùng đọc từ claim sub của access token.</summary>
    private static string UserIdOf(string token)
    {
        var payload = token.Split('.')[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
        return JsonDocument.Parse(Convert.FromBase64String(payload)).RootElement.GetProperty("sub").GetString()!;
    }
}
