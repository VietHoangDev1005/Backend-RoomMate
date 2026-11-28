using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RoomMate.Presentation.BackgroundServices;
using RoomMate.Tests.Infrastructure;

namespace RoomMate.Tests;

/// <summary>FR-ADM-02, 05, 06, 08, 09, FR-RPT-01, BR-07, BR-36, BR-81, BR-82 và vai trò Staff (CSKH).</summary>
public sealed class AdminModerationTests(ApiFactory api) : ApiTestBase(api)
{
    [Fact]
    public async Task Admin_creates_staff_who_can_moderate_but_not_run_the_system()
    {
        var admin = await CreateAdmin();
        var email = NewEmail();
        var created = await Post("/api/admin/staff", new { email, fullName = "Nhân viên CSKH", password = GoodPassword }, accessToken: admin);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(("Staff", true), ((await Json(created)).GetProperty("role").GetString(), (await Json(created)).GetProperty("isVerified").GetBoolean()));
        await AssertError(await Post("/api/admin/staff", new { email, fullName = "Trùng", password = GoodPassword }, accessToken: admin),
            HttpStatusCode.Conflict, "EMAIL_ALREADY_REGISTERED");
        await AssertError(await Post("/api/admin/staff", new { email = "sai", fullName = "", password = "123" }, accessToken: admin),
            HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        // Staff không tự đăng ký được.
        await AssertError(await Register(new { role = "Staff", email = NewEmail(), password = GoodPassword, fullName = "X", acceptTerms = true }),
            HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        var staff = AccessOf(await Json(await Post("/api/auth/login", new { account = email, password = GoodPassword })));
        foreach (var url in new[] { "/api/admin/dashboard", "/api/admin/rooms/pending", "/api/admin/reports", "/api/admin/users" })
            Assert.True((await Send(HttpMethod.Get, url, null, staff)).StatusCode == HttpStatusCode.OK, url);
        foreach (var url in new[] { "/api/admin/audit-logs", "/api/admin/jobs", "/api/admin/amenities" })
            await AssertError(await Send(HttpMethod.Get, url, null, staff), HttpStatusCode.Forbidden, "FORBIDDEN");
        await AssertError(await Post("/api/admin/staff", new { email = NewEmail(), fullName = "Y", password = GoodPassword }, accessToken: staff),
            HttpStatusCode.Forbidden, "FORBIDDEN");

        // Người dùng thường không vào được trang quản trị.
        var tenant = AccessOf(await CreateVerifiedAccount(NewEmail()));
        await AssertError(await Send(HttpMethod.Get, "/api/admin/dashboard", null, tenant), HttpStatusCode.Forbidden, "FORBIDDEN");
    }

    [Fact]
    public async Task Locking_follows_the_role_rules_and_signs_the_user_out()
    {
        var admin = await CreateAdmin();
        var adminId = await IdOfToken(admin);
        var (staff, staffId) = await CreateStaff(admin);
        var (otherStaff, otherStaffId) = await CreateStaff(admin);
        var tenantEmail = NewEmail();
        var session = await CreateVerifiedAccount(tenantEmail);
        var tenantId = await UserId(tenantEmail);
        var device = "fcm-" + Guid.NewGuid().ToString("N");
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Put, "/api/users/me/push-token",
            new { refreshToken = RefreshOf(session), fcmToken = device, platform = "Android" }, AccessOf(session))).StatusCode);

        await AssertError(await Lock(staff, tenantId, ""), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        var locked = await Json(await Lock(staff, tenantId, "Đăng tin lừa đảo"));
        Assert.Equal(("Locked", "Đăng tin lừa đảo"), (locked.GetProperty("status").GetString(), locked.GetProperty("lockReason").GetString()));
        await AssertError(await Lock(staff, tenantId, "Lần nữa"), HttpStatusCode.Conflict, "USER_ALREADY_LOCKED");

        // BR-82: người bị khóa nhận thông báo đẩy kèm lý do.
        var push = await Api.Push.WaitForAsync(device, "AccountLocked");
        Assert.Contains("Đăng tin lừa đảo", push!.Body);

        // BR-07: không đăng nhập được, phiên cũ không làm mới được.
        await AssertError(await Post("/api/auth/login", new { account = tenantEmail, password = GoodPassword }), HttpStatusCode.Forbidden, "ACCOUNT_LOCKED");
        Assert.NotEqual(HttpStatusCode.OK, (await Post("/api/auth/refresh", new { refreshToken = RefreshOf(session) })).StatusCode);

        // Staff không khóa được Staff khác, không ai khóa được Admin hay chính mình.
        await AssertError(await Lock(staff, otherStaffId, "Thử"), HttpStatusCode.Forbidden, "USER_PROTECTED");
        await AssertError(await Lock(staff, staffId, "Thử"), HttpStatusCode.Forbidden, "USER_PROTECTED");
        await AssertError(await Lock(admin, adminId, "Thử"), HttpStatusCode.Forbidden, "USER_PROTECTED");
        await AssertError(await Lock(staff, adminId, "Thử"), HttpStatusCode.Forbidden, "USER_PROTECTED");
        Assert.Equal(HttpStatusCode.OK, (await Lock(admin, otherStaffId, "Nghỉ việc")).StatusCode);
        // Staff bị khóa mất quyền ngay, dù access token chưa hết hạn.
        await AssertError(await Send(HttpMethod.Get, "/api/admin/dashboard", null, otherStaff), HttpStatusCode.Unauthorized, "UNAUTHORIZED");

        Assert.Equal(HttpStatusCode.OK, (await Post($"/api/admin/users/{tenantId}/unlock", null, accessToken: staff)).StatusCode);
        await AssertError(await Post($"/api/admin/users/{tenantId}/unlock", null, accessToken: staff), HttpStatusCode.Conflict, "USER_NOT_LOCKED");
        Assert.Equal(HttpStatusCode.OK, (await Post("/api/auth/login", new { account = tenantEmail, password = GoodPassword })).StatusCode);

        // BR-81: nhật ký ghi người làm là Staff.
        var logs = await Json(await Send(HttpMethod.Get, $"/api/admin/audit-logs?targetType=User&targetId={tenantId}", null, admin));
        var actions = logs.GetProperty("items").EnumerateArray().Select(l => (l.GetProperty("action").GetString(), l.GetProperty("actorRole").GetString())).ToList();
        Assert.Equal([("UnlockUser", "Staff"), ("LockUser", "Staff")], actions);
    }

    [Fact]
    public async Task Locked_landlord_listings_stop_showing()
    {
        var admin = await CreateAdmin();
        var (wardId, _) = await CreateWard();
        var email = NewEmail();
        var landlord = AccessOf(await CreateVerifiedAccount(email, NewPhone(), "Landlord"));
        var room = await CreateRoom(landlord, await CreateProperty(landlord, wardId));
        await Approve(room);
        Assert.Equal(HttpStatusCode.OK, (await Client.GetAsync($"/api/rooms/{room}")).StatusCode);

        var landlordId = await UserId(email);
        await Lock(admin, landlordId, "Tin giả");
        await AssertError(await Client.GetAsync($"/api/rooms/{room}"), HttpStatusCode.NotFound, "ROOM_NOT_FOUND");

        // Admin vẫn xem được hồ sơ và tin của người bị khóa.
        var detail = await Json(await Send(HttpMethod.Get, $"/api/admin/users/{landlordId}", null, admin));
        Assert.Equal("Locked", detail.GetProperty("user").GetProperty("status").GetString());
        Assert.Equal(room, Assert.Single(detail.GetProperty("rooms").EnumerateArray()).GetProperty("id").GetString());
    }

    [Fact]
    public async Task Users_are_found_by_unaccented_name_email_or_phone()
    {
        var admin = await CreateAdmin();
        var tag = Guid.NewGuid().ToString("N")[..8];
        var phone = NewPhone();
        var email = NewEmail();
        await Register(new { role = "Landlord", email, password = GoodPassword, fullName = $"Nguyễn Văn Hùng {tag}", phone, acceptTerms = true });
        await Verify(email, Api.Emails.LastCodeFor(email));

        async Task<List<string?>> Find(string query) => (await Json(await Send(HttpMethod.Get, $"/api/admin/users?q={Uri.EscapeDataString(query)}", null, admin)))
            .GetProperty("items").EnumerateArray().Select(u => u.GetProperty("email").GetString()).ToList();
        Assert.Equal([email], await Find($"nguyen van hung {tag}"));
        Assert.Equal([email], await Find(email.ToUpperInvariant()));
        Assert.Equal([email], await Find(phone));

        var landlords = await Json(await Send(HttpMethod.Get, $"/api/admin/users?q={tag}&role=landlord&status=Active", null, admin));
        Assert.Equal(1, landlords.GetProperty("totalCount").GetInt32());
        Assert.Equal(0, (await Json(await Send(HttpMethod.Get, $"/api/admin/users?q={tag}&role=Tenant", null, admin))).GetProperty("totalCount").GetInt32());
        await AssertError(await Send(HttpMethod.Get, "/api/admin/users?role=Owner", null, admin), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        await AssertError(await Send(HttpMethod.Get, $"/api/admin/users/{Guid.NewGuid()}", null, admin), HttpStatusCode.NotFound, "USER_NOT_FOUND");
    }

    [Fact]
    public async Task Five_reporters_hide_a_room_and_dismissing_brings_it_back()
    {
        var admin = await CreateAdmin();
        var (wardId, _) = await CreateWard();
        var landlordEmail = NewEmail();
        var landlord = AccessOf(await CreateVerifiedAccount(landlordEmail, NewPhone(), "Landlord"));
        var room = await CreateRoom(landlord, await CreateProperty(landlord, wardId));
        await Approve(room);

        // Không báo cáo được tin của chính mình; mỗi người một báo cáo đang mở.
        await AssertError(await ReportRoom(landlord, room), HttpStatusCode.NotFound, "REPORT_TARGET_NOT_FOUND");
        var tenants = new List<string>();
        for (var i = 0; i < 5; i++) tenants.Add(AccessOf(await CreateVerifiedAccount(NewEmail())));
        for (var i = 0; i < 4; i++) Assert.Equal(HttpStatusCode.Created, (await ReportRoom(tenants[i], room)).StatusCode);
        await AssertError(await ReportRoom(tenants[0], room), HttpStatusCode.Conflict, "REPORT_EXISTS");
        Assert.Equal("Approved", await ApprovalOf(room));

        // BR-36: người thứ 5 báo cáo thì tin tự Tạm ẩn và chủ trọ được báo.
        Assert.Equal(HttpStatusCode.Created, (await ReportRoom(tenants[4], room)).StatusCode);
        Assert.Equal("Suspended", await ApprovalOf(room));
        Assert.Equal(1L, await Api.ScalarAsync<long>(
            "select count(*) from notifications n join users u on u.id = n.user_id where u.email = @e and n.type = 'ListingSuspended'", ("e", landlordEmail)));

        var list = await Json(await Send(HttpMethod.Get, "/api/admin/reports?targetType=room", null, admin));
        var group = list.GetProperty("items").EnumerateArray().Single(g => g.GetProperty("target").GetProperty("id").GetString() == room);
        Assert.Equal((5, true), (group.GetProperty("openCount").GetInt32(), group.GetProperty("target").GetProperty("isHidden").GetBoolean()));
        Assert.Equal(5, group.GetProperty("reasons").GetProperty("FakeOrScam").GetInt32());
        Assert.Equal(landlordEmail, group.GetProperty("target").GetProperty("owner").GetProperty("email").GetString());

        // Báo cáo sai: bỏ qua thì tin tự mở lại, các báo cáo chuyển Dismissed.
        var result = await Json(await Resolve(admin, "Room", room, "None", null));
        Assert.Equal((5, "Dismissed"), (result.GetProperty("resolved").GetInt32(), result.GetProperty("status").GetString()));
        Assert.Equal("Approved", await ApprovalOf(room));
        var detail = await Json(await Send(HttpMethod.Get, $"/api/admin/reports/Room/{room}", null, admin));
        Assert.All(detail.GetProperty("reports").EnumerateArray(), r => Assert.Equal("Dismissed", r.GetProperty("status").GetString()));
        await AssertError(await Resolve(admin, "Room", room, "None", null), HttpStatusCode.NotFound, "NO_OPEN_REPORTS");

        // Báo cáo mới đúng: ẩn tin kèm lý do (BR-80), ghi nhật ký.
        await ReportRoom(tenants[0], room);
        await AssertError(await Resolve(admin, "Room", room, "HideContent", null), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        Assert.Equal("ActionTaken", (await Json(await Resolve(admin, "Room", room, "HideContent", "Ảnh không đúng thực tế"))).GetProperty("status").GetString());
        Assert.Equal("Suspended", await ApprovalOf(room));
        Assert.Equal(1L, await Api.ScalarAsync<long>(
            "select count(*) from audit_logs where action = 'ResolveReport' and target_id = @t and reason like 'HideContent%'", ("t", "Room:" + room)));
    }

    [Fact]
    public async Task Reviews_messages_and_users_get_the_right_actions()
    {
        var staff = (await CreateStaff(await CreateAdmin())).Token;
        var (wardId, _) = await CreateWard();
        var landlordEmail = NewEmail();
        var landlord = AccessOf(await CreateVerifiedAccount(landlordEmail, NewPhone(), "Landlord"));
        var room = await CreateRoom(landlord, await CreateProperty(landlord, wardId));
        await Approve(room);
        var tenantEmail = NewEmail();
        var tenant = AccessOf(await CreateVerifiedAccount(tenantEmail));
        var tenantId = await UserId(tenantEmail);

        // Đánh giá: người viết không tự báo cáo được; Staff ẩn đánh giá.
        var reviewId = (await Api.ScalarAsync<Guid>(
            "insert into reviews (room_id, reviewer_id, rating, comment) values (@r, @u, 1, 'Chủ trọ lừa đảo, đừng thuê!') returning id",
            ("r", Guid.Parse(room)), ("u", tenantId))).ToString();
        await AssertError(await Report(tenant, "Review", reviewId), HttpStatusCode.NotFound, "REPORT_TARGET_NOT_FOUND");
        Assert.Equal(HttpStatusCode.Created, (await Report(landlord, "Review", reviewId)).StatusCode);
        await Resolve(staff, "Review", reviewId, "HideContent", "Nội dung xúc phạm");
        Assert.True(await Api.ScalarAsync<bool>("select is_hidden from reviews where id = @id", ("id", Guid.Parse(reviewId))));
        await AssertError(await Report(tenant, "Review", Guid.NewGuid().ToString()), HttpStatusCode.NotFound, "REPORT_TARGET_NOT_FOUND");

        // Tin nhắn: khóa người gửi, tin nhắn vẫn còn.
        var conversation = (await Json(await Post($"/api/rooms/{room}/conversations", null, accessToken: tenant))).GetProperty("id").GetString();
        var messageId = (await Json(await Post($"/api/conversations/{conversation}/messages", new { content = "Chuyển cọc vào tài khoản riêng nhé" }, accessToken: landlord)))
            .GetProperty("id").GetInt64().ToString();
        Assert.Equal(HttpStatusCode.Created, (await Report(tenant, "Message", messageId)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Resolve(staff, "Message", messageId, "LockUser", "Lừa đảo đặt cọc")).StatusCode);
        Assert.Equal(("Locked", "Lừa đảo đặt cọc"), (
            await Api.ScalarAsync<string>("select status from users where email = @e", ("e", landlordEmail)),
            await Api.ScalarAsync<string>("select lock_reason from users where email = @e", ("e", landlordEmail))));

        // Người bị khóa không báo cáo được nữa.
        await AssertError(await Report(landlord, "User", tenantId.ToString()), HttpStatusCode.Forbidden, "ACCOUNT_LOCKED");

        // Người dùng: không có "ẩn nội dung"; hội thoại chỉ bỏ qua được.
        var other = AccessOf(await CreateVerifiedAccount(NewEmail()));
        Assert.Equal(HttpStatusCode.Created, (await Report(other, "User", tenantId.ToString())).StatusCode);
        await AssertError(await Resolve(staff, "User", tenantId.ToString(), "HideContent", "x"), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        Assert.Equal(HttpStatusCode.Created, (await Report(tenant, "Conversation", conversation!)).StatusCode);
        await AssertError(await Resolve(staff, "Conversation", conversation!, "LockUser", "x"), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        Assert.Equal(HttpStatusCode.OK, (await Resolve(staff, "Conversation", conversation!, "none", null)).StatusCode);
        await AssertError(await Resolve(staff, "Planet", "1", "None", null), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    [Fact]
    public async Task Dashboard_counts_users_listings_reports_and_daily_quotas()
    {
        var admin = await CreateAdmin();
        var (wardId, _) = await CreateWard();
        var landlord = await Landlord();
        await CreateRoom(landlord, await CreateProperty(landlord, wardId));
        await Api.ExecuteAsync("insert into external_logs (provider, success, counted_toward_quota) values ('Smtp', true, true), ('Smtp', true, false)");

        var d = await Json(await Send(HttpMethod.Get, "/api/admin/dashboard", null, admin));
        var roles = d.GetProperty("usersByRole");
        Assert.All(new[] { "Tenant", "Landlord", "Staff", "Admin" }, r => Assert.True(roles.TryGetProperty(r, out _), r));
        Assert.True(roles.GetProperty("Admin").GetInt32() >= 1);
        Assert.True(d.GetProperty("newUsersLast30Days").GetInt32() >= d.GetProperty("newUsersLast7Days").GetInt32());
        Assert.True(d.GetProperty("pendingRooms").GetInt32() >= 1);
        Assert.Equal(d.GetProperty("pendingRooms").GetInt32(), d.GetProperty("roomsByApproval").GetProperty("PendingReview").GetInt32());

        var quotas = d.GetProperty("quotas").EnumerateArray().ToDictionary(q => q.GetProperty("provider").GetString()!);
        Assert.Equal(["Gemini", "OpenRouteService", "Smtp"], quotas.Keys.Order());
        Assert.Equal(500, quotas["Smtp"].GetProperty("limit").GetInt32());
        Assert.True(quotas["Smtp"].GetProperty("used").GetInt32() >= 1);
    }

    [Fact]
    public async Task Job_status_shows_the_last_run_and_its_result()
    {
        var monitor = Api.Services.GetRequiredService<JobMonitor>();
        var name = "TestJob" + Guid.NewGuid().ToString("N")[..6];
        await monitor.RunAsync(name, () => Task.FromResult(3), CancellationToken.None);
        await monitor.RunAsync<int>(name, () => throw new InvalidOperationException("Database is down"), CancellationToken.None);

        var jobs = await Json(await Send(HttpMethod.Get, "/api/admin/jobs", null, await CreateAdmin()));
        var job = jobs.EnumerateArray().Single(j => j.GetProperty("name").GetString() == name);
        Assert.Equal((2, 1, false), (job.GetProperty("runs").GetInt32(), job.GetProperty("failures").GetInt32(), job.GetProperty("lastSucceeded").GetBoolean()));
        Assert.Equal(("3", "Database is down"), (job.GetProperty("lastResult").GetString(), job.GetProperty("lastError").GetString()));
        Assert.NotEqual(JsonValueKind.Null, job.GetProperty("lastSucceededAt").ValueKind);
        // Các job thật chạy ngay khi API khởi động.
        Assert.Contains(jobs.EnumerateArray(), j => j.GetProperty("name").GetString() == nameof(ListingMaintenanceJob));
    }

    // ---------- Helpers ----------

    private Task<Guid> UserId(string email) => Api.ScalarAsync<Guid>("select id from users where email = @e", ("e", email));

    private async Task<Guid> IdOfToken(string token) =>
        Guid.Parse((await Json(await Send(HttpMethod.Get, "/api/users/me", null, token))).GetProperty("id").GetString()!);

    private async Task<(string Token, Guid Id)> CreateStaff(string admin)
    {
        var email = NewEmail();
        var created = await Json(await Post("/api/admin/staff", new { email, fullName = "Nhân viên", password = GoodPassword }, accessToken: admin));
        var token = AccessOf(await Json(await Post("/api/auth/login", new { account = email, password = GoodPassword })));
        return (token, Guid.Parse(created.GetProperty("id").GetString()!));
    }

    private Task<HttpResponseMessage> Lock(string actor, Guid userId, string reason) =>
        Post($"/api/admin/users/{userId}/lock", new { reason }, accessToken: actor);

    private Task<HttpResponseMessage> ReportRoom(string token, string room) => Report(token, "Room", room);

    private Task<HttpResponseMessage> Report(string token, string type, string id) =>
        Post("/api/reports", new { targetType = type, targetId = id, reason = "FakeOrScam", description = "Có dấu hiệu lừa đảo" }, accessToken: token);

    private Task<HttpResponseMessage> Resolve(string actor, string type, string id, string action, string? note) =>
        Post($"/api/admin/reports/{type}/{id}/resolve", new { action, note }, accessToken: actor);
}
