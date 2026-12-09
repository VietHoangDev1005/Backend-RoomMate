using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using RoomMate.Presentation.BackgroundServices;
using RoomMate.Tests.Infrastructure;

namespace RoomMate.Tests;

/// <summary>FR-NOTI-01 đến FR-NOTI-03, FR-APT-05, BR-15, BR-33, BR-38.</summary>
public sealed class NotificationTests(ApiFactory api) : ApiTestBase(api)
{
    [Fact]
    public async Task Every_viewing_change_notifies_the_other_side()
    {
        var s = await Setup();
        var id = await Book(s, Slot(1, 10));

        var requested = await Latest(s.Landlord);
        Assert.Equal("AppointmentRequested", requested.GetProperty("type").GetString());
        Assert.Contains("Phòng trọ 20m² gần Bách khoa", requested.GetProperty("body").GetString());
        Assert.Contains("10:00", requested.GetProperty("body").GetString());
        Assert.Equal(id, requested.GetProperty("data").GetProperty("appointmentId").GetString());
        // data.args: giá trị gốc của câu để web/app dựng lại bằng ngôn ngữ người dùng (giờ là UTC dạng ISO 8601).
        var args = requested.GetProperty("data").GetProperty("args");
        Assert.Equal("Phòng trọ 20m² gần Bách khoa", args.GetProperty("room").GetString());
        Assert.Equal("Test User", args.GetProperty("name").GetString());
        var time = DateTimeOffset.Parse(args.GetProperty("time").GetString()!);
        Assert.Equal(10, time.ToOffset(TimeSpan.FromHours(7)).Hour);

        await Post($"/api/appointments/{id}/confirm", null, accessToken: s.Landlord);
        Assert.Equal("AppointmentConfirmed", (await Latest(s.Tenant)).GetProperty("type").GetString());

        await Post($"/api/appointments/{id}/cancel", new { reason = "Bận đột xuất" }, accessToken: s.Tenant);
        var cancelled = await Latest(s.Landlord);
        Assert.Equal("AppointmentCancelled", cancelled.GetProperty("type").GetString());
        Assert.Contains("Bận đột xuất", cancelled.GetProperty("body").GetString());
    }

    [Fact]
    public async Task Text_is_english_only()
    {
        var s = await Setup();
        await Book(s, Slot(1, 10));
        var notification = await Latest(s.Landlord);
        Assert.Equal("New viewing request", notification.GetProperty("title").GetString());
        Assert.StartsWith("Test User wants to view", notification.GetProperty("body").GetString());
        Assert.Equal("New viewing request", await Api.ScalarAsync<string>(
            "select title from notifications where id = @id", ("id", Guid.Parse(notification.GetProperty("id").GetString()!))));
    }

    [Fact]
    public async Task Notification_center_pages_counts_and_marks_read()
    {
        var s = await Setup();
        for (var i = 0; i < 3; i++) await Book(s, Slot(1, 9 + i), await ApprovedRoom(s.LandlordToken, s.PropertyId));

        var first = await Json(await Send(HttpMethod.Get, "/api/notifications?limit=2", null, s.Landlord));
        Assert.Equal((2, 3), (first.GetProperty("items").GetArrayLength(), first.GetProperty("unreadCount").GetInt32()));
        var next = first.GetProperty("nextBefore").GetString();
        var second = await Json(await Send(HttpMethod.Get, $"/api/notifications?limit=2&before={next}", null, s.Landlord));
        Assert.Equal(1, second.GetProperty("items").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, second.GetProperty("nextBefore").ValueKind);

        var oneId = first.GetProperty("items")[0].GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.OK, (await Post($"/api/notifications/{oneId}/read", null, accessToken: s.Landlord)).StatusCode);
        Assert.Equal(2, (await Json(await Send(HttpMethod.Get, "/api/notifications/unread-count", null, s.Landlord))).GetProperty("unreadCount").GetInt32());
        await AssertError(await Post($"/api/notifications/{oneId}/read", null, accessToken: s.Tenant), HttpStatusCode.NotFound, "NOTIFICATION_NOT_FOUND");

        Assert.Equal(HttpStatusCode.OK, (await Post("/api/notifications/read-all", null, accessToken: s.Landlord)).StatusCode);
        Assert.Equal(0, (await Json(await Send(HttpMethod.Get, "/api/notifications/unread-count", null, s.Landlord))).GetProperty("unreadCount").GetInt32());
    }

    [Fact]
    public async Task Push_goes_to_each_signed_in_device_except_muted_types_and_ended_sessions()
    {
        var s = await Setup();
        var deviceA = "fcm-a-" + Guid.NewGuid().ToString("N");
        var deviceB = "fcm-b-" + Guid.NewGuid().ToString("N");
        await RegisterDevice(s.LandlordSession, deviceA, "Android");
        var second = await Json(await Post("/api/auth/login", new { account = s.LandlordEmail, password = GoodPassword }));
        await RegisterDevice(second, deviceB, "Web");

        await Book(s, Slot(1, 10));
        var push = await Api.Push.WaitForAsync(deviceA, "AppointmentRequested");
        Assert.NotNull(push);
        Assert.NotNull(await Api.Push.WaitForAsync(deviceB, "AppointmentRequested"));
        Assert.Equal("AppointmentRequested", push.Data["type"]);
        Assert.True(push.Data.ContainsKey("notificationId") && push.Data.ContainsKey("appointmentId"));

        // FR-NOTI-03: tắt loại này thì không đẩy, nhưng vẫn có trong trung tâm thông báo.
        var settings = await Json(await Send(HttpMethod.Put, "/api/users/me/notification-settings",
            new { mutedTypes = new[] { "appointmentcancelled" } }, AccessOf(s.LandlordSession)));
        Assert.Equal("AppointmentCancelled", settings.GetProperty("mutedTypes")[0].GetString());
        await AssertError(await Send(HttpMethod.Put, "/api/users/me/notification-settings", new { mutedTypes = new[] { "Spam" } },
            AccessOf(s.LandlordSession)), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        var other = await Book(s, Slot(2, 10), await ApprovedRoom(s.LandlordToken, s.PropertyId));
        await Post($"/api/appointments/{other}/cancel", new { reason = "Đổi ý" }, accessToken: s.Tenant);
        Assert.Equal("AppointmentCancelled", (await Latest(s.Landlord)).GetProperty("type").GetString());
        Assert.Null(await Api.Push.WaitForAsync(deviceA, "AppointmentCancelled", TimeSpan.FromSeconds(1)));

        // Đăng xuất thiết bị B: không nhận nữa. Token A bị Firebase báo không hợp lệ: bị gỡ khỏi database.
        await Post("/api/auth/logout", new { refreshToken = RefreshOf(second) });
        var deviceBBefore = Api.Push.Sent.Count(x => x.Token == deviceB);
        Api.Push.InvalidTokens[deviceA] = true;
        await Book(s, Slot(3, 10), await ApprovedRoom(s.LandlordToken, s.PropertyId));
        Assert.NotNull(await Api.Push.WaitForAsync(deviceA, "AppointmentRequested"));
        await WaitUntil(async () => await Api.ScalarAsync<long>("select count(*) from refresh_tokens where fcm_token = @t", ("t", deviceA)) == 0);
        Assert.Equal(deviceBBefore, Api.Push.Sent.Count(x => x.Token == deviceB));

        await AssertError(await Send(HttpMethod.Put, "/api/users/me/push-token", new { refreshToken = "nope", fcmToken = "x", platform = "Android" },
            AccessOf(s.LandlordSession)), HttpStatusCode.NotFound, "SESSION_NOT_FOUND");
        await AssertError(await Send(HttpMethod.Put, "/api/users/me/push-token", new { refreshToken = RefreshOf(s.LandlordSession), fcmToken = "x", platform = "Phone" },
            AccessOf(s.LandlordSession)), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    [Fact]
    public async Task A_shared_device_only_receives_the_latest_account()
    {
        var s = await Setup();
        var device = "fcm-shared-" + Guid.NewGuid().ToString("N");
        await RegisterDevice(s.LandlordSession, device, "Android");
        await RegisterDevice(s.TenantSession, device, "Android");
        Assert.Equal(1, await Api.ScalarAsync<long>("select count(*) from refresh_tokens where fcm_token = @t", ("t", device)));
        Assert.Equal(s.TenantId, await Api.ScalarAsync<Guid>("select user_id from refresh_tokens where fcm_token = @t", ("t", device)));
    }

    [Fact]
    public async Task Open_apps_receive_notifications_in_real_time()
    {
        var s = await Setup();
        var received = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var connection = Connect(s.Landlord);
        connection.On<JsonElement>("notification", n => received.TrySetResult(n));
        await connection.StartAsync();

        await Book(s, Slot(1, 10));
        var notification = await received.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("AppointmentRequested", notification.GetProperty("type").GetString());

        await using var anonymous = Connect(null);
        await Assert.ThrowsAnyAsync<Exception>(() => anonymous.StartAsync());
    }

    [Fact]
    public async Task Scheduled_reminders_are_sent_once_and_old_notifications_are_removed()
    {
        var s = await Setup();
        var id = await Book(s, Slot(1, 10));
        await Post($"/api/appointments/{id}/confirm", null, accessToken: s.Landlord);
        // Mốc thời gian theo đồng hồ của ứng dụng (test khác có thể đã tua đồng hồ giả lệch khỏi giờ database).
        var now = Api.Time.GetUtcNow().UtcDateTime;
        await Api.ExecuteAsync("update appointments set scheduled_at = @t where id = @id", ("t", now.AddMinutes(90)), ("id", Guid.Parse(id)));
        await Api.ExecuteAsync("update rooms set approval_status = 'Approved', last_confirmed_at = @t where id = @id",
            ("t", now.AddDays(-31)), ("id", Guid.Parse(s.Room)));
        await Api.ExecuteAsync("""
            insert into notifications (user_id, type, title, body, created_at) values (@u, 'ListingApproved', 'Cũ', 'Cũ', @t)
            """, ("u", s.LandlordId), ("t", now.AddDays(-91)));

        var job = Api.Services.GetRequiredService<NotificationJob>();
        var first = await job.RunOnceAsync(CancellationToken.None);
        Assert.True(first.AppointmentReminders >= 1, $"appointment reminders {first}");
        Assert.True(first.ListingReminders >= 1, $"listing reminders {first}");
        Assert.True(first.Deleted >= 1, $"deleted {first}");
        await job.RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, await Count(s.TenantId, "AppointmentReminder"));
        Assert.Equal(1, await Count(s.LandlordId, "AppointmentReminder"));
        Assert.Equal(1, await Count(s.LandlordId, "ConfirmAvailableReminder"));
        Assert.Equal(0, await Api.ScalarAsync<long>("select count(*) from notifications where user_id = @u and title = 'Cũ'", ("u", s.LandlordId)));

        // Chủ trọ xác nhận còn trống sau lần nhắc trước, rồi lại quá 30 ngày: được nhắc lần nữa.
        await Api.ExecuteAsync("""
            update notifications set created_at = @t where user_id = @u and type = 'ConfirmAvailableReminder'
            """, ("u", s.LandlordId), ("t", now.AddDays(-40)));
        await Api.ExecuteAsync("update rooms set last_confirmed_at = @t where id = @id", ("t", now.AddDays(-31)), ("id", Guid.Parse(s.Room)));
        await job.RunOnceAsync(CancellationToken.None);
        Assert.Equal(2, await Count(s.LandlordId, "ConfirmAvailableReminder"));
    }

    [Fact]
    public async Task Listing_review_results_and_reviews_are_notified()
    {
        var s = await Setup();
        var admin = await CreateAdmin();
        var pending = await CreateRoom(s.Landlord, s.PropertyId);
        var version = (await Json(await Send(HttpMethod.Get, $"/api/admin/rooms/{pending}", null, admin))).GetProperty("room").GetProperty("updatedAt");
        await Post($"/api/admin/rooms/{pending}/reject", new { updatedAt = version, reasons = new[] { "WrongPhotos" }, note = "Ảnh mờ" }, accessToken: admin);
        var rejected = await Latest(s.Landlord);
        Assert.Equal("ListingRejected", rejected.GetProperty("type").GetString());
        Assert.Contains("WrongPhotos: Ảnh mờ", rejected.GetProperty("body").GetString());
        var rejection = rejected.GetProperty("data").GetProperty("args");
        Assert.Equal(("WrongPhotos", "Ảnh mờ"), (rejection.GetProperty("reasons").GetString(), rejection.GetProperty("note").GetString()));
        Assert.Equal(pending, rejected.GetProperty("data").GetProperty("roomId").GetString());

        await Api.ExecuteAsync("""
            insert into appointments (room_id, tenant_id, landlord_id, scheduled_at, status) values (@r, @t, @l, now() - interval '3 hours', 'Completed')
            """, ("r", Guid.Parse(s.Room)), ("t", s.TenantId), ("l", s.LandlordId));
        var review = await Json(await Post($"/api/rooms/{s.Room}/reviews", new { rating = 4, comment = "Phòng ổn, giá hợp lý." }, accessToken: s.Tenant));
        Assert.Equal("ReviewReceived", (await Latest(s.Landlord)).GetProperty("type").GetString());
        await Post($"/api/reviews/{review.GetProperty("id")}/reply", new { reply = "Cảm ơn bạn" }, accessToken: s.Landlord);
        Assert.Equal("ReviewReplied", (await Latest(s.Tenant)).GetProperty("type").GetString());
    }

    [Fact]
    public async Task Expired_and_completed_viewings_are_notified_by_the_job()
    {
        var s = await Setup();
        var expired = await Book(s, Slot(1, 10));
        var done = await Book(s, Slot(1, 11), await ApprovedRoom(s.LandlordToken, s.PropertyId));
        await Post($"/api/appointments/{done}/confirm", null, accessToken: s.Landlord);
        var now = Api.Time.GetUtcNow().UtcDateTime;
        await Api.ExecuteAsync("update appointments set scheduled_at = @t where id = @id", ("t", now.AddMinutes(-1)), ("id", Guid.Parse(expired)));
        await Api.ExecuteAsync("update appointments set scheduled_at = @t where id = @id", ("t", now.AddHours(-3)), ("id", Guid.Parse(done)));

        await Api.Services.GetRequiredService<AppointmentStatusJob>().RunOnceAsync(CancellationToken.None);
        Assert.Equal(1, await Count(s.TenantId, "AppointmentExpired"));
        Assert.Equal(1, await Count(s.TenantId, "AppointmentCompleted"));
    }

    // ---------- Helpers ----------

    private sealed record Scene(
        string Tenant, JsonElement TenantSession, Guid TenantId, string Landlord, JsonElement LandlordSession, Guid LandlordId,
        string LandlordEmail, string PropertyId, string Room)
    {
        public string LandlordToken => Landlord;
    }

    private async Task<Scene> Setup()
    {
        var (wardId, _) = await CreateWard();
        var landlordEmail = NewEmail();
        var landlordSession = await CreateVerifiedAccount(landlordEmail, NewPhone(), "Landlord");
        var landlord = AccessOf(landlordSession);
        var propertyId = await CreateProperty(landlord, wardId);
        var tenantEmail = NewEmail();
        var tenantSession = await CreateVerifiedAccount(tenantEmail);
        return new Scene(AccessOf(tenantSession), tenantSession, await UserId(tenantEmail), landlord, landlordSession,
            await UserId(landlordEmail), landlordEmail, propertyId, await ApprovedRoom(landlord, propertyId));
    }

    private Task<Guid> UserId(string email) => Api.ScalarAsync<Guid>("select id from users where email = @e", ("e", email));

    private async Task<string> ApprovedRoom(string landlord, string propertyId)
    {
        var id = await CreateRoom(landlord, propertyId);
        await Approve(id);
        return id;
    }

    private async Task<string> Book(Scene s, DateTime at, string? roomId = null)
    {
        var res = await Post($"/api/rooms/{roomId ?? s.Room}/appointments", new { scheduledAt = at }, accessToken: s.Tenant);
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        return (await Json(res)).GetProperty("id").GetString()!;
    }

    private async Task RegisterDevice(JsonElement session, string fcmToken, string platform) =>
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Put, "/api/users/me/push-token",
            new { refreshToken = RefreshOf(session), fcmToken, platform }, AccessOf(session))).StatusCode);

    private async Task<JsonElement> Latest(string token) =>
        (await Json(await Send(HttpMethod.Get, "/api/notifications?limit=1", null, token))).GetProperty("items")[0];

    private Task<long> Count(Guid userId, string type) =>
        Api.ScalarAsync<long>("select count(*) from notifications where user_id = @u and type = @t", ("u", userId), ("t", type));

    private HubConnection Connect(string? token) => new HubConnectionBuilder()
        .WithUrl(new Uri(Api.Server.BaseAddress, "hubs/realtime"), o =>
        {
            o.HttpMessageHandlerFactory = _ => Api.Server.CreateHandler();
            o.Transports = HttpTransportType.LongPolling;
            if (token is not null) o.AccessTokenProvider = () => Task.FromResult<string?>(token);
        })
        .Build();

    private static async Task WaitUntil(Func<Task<bool>> condition)
    {
        for (var i = 0; i < 100 && !await condition(); i++) await Task.Delay(50);
        Assert.True(await condition());
    }

    private DateTime Slot(int days, int hour)
    {
        var vnToday = (Api.Time.GetUtcNow().UtcDateTime + TimeSpan.FromHours(7)).Date;
        return DateTime.SpecifyKind(vnToday.AddDays(days).AddHours(hour) - TimeSpan.FromHours(7), DateTimeKind.Utc);
    }
}
