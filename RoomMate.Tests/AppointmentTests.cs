using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RoomMate.Presentation.BackgroundServices;
using RoomMate.Tests.Infrastructure;

namespace RoomMate.Tests;

/// <summary>FR-APT-01 đến FR-APT-04, BR-32, BR-33.</summary>
public sealed class AppointmentTests(ApiFactory api) : ApiTestBase(api)
{
    [Fact]
    public async Task Only_signed_in_tenants_book_and_viewings_start_pending()
    {
        var s = await Setup();
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(Book(s.Room), new { scheduledAt = Slot(1, 10) })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(Book(s.Room), new { scheduledAt = Slot(1, 10) }, accessToken: s.Landlord)).StatusCode);

        var res = await Post(Book(s.Room), new { scheduledAt = Slot(1, 10, seconds: 42), note = "Tôi đến cùng bạn" }, accessToken: s.Tenant);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var appointment = await Json(res);
        Assert.Equal("Pending", appointment.GetProperty("status").GetString());
        Assert.Equal(Slot(1, 10), appointment.GetProperty("scheduledAt").GetDateTime().ToUniversalTime());
        Assert.Equal("Tôi đến cùng bạn", appointment.GetProperty("note").GetString());
        Assert.Equal("Nhà trọ Hoa Sen", appointment.GetProperty("propertyName").GetString());
    }

    [Fact]
    public async Task Viewing_time_must_follow_the_booking_window()
    {
        var s = await Setup();
        var now = Api.Time.GetUtcNow().UtcDateTime;
        var invalid = new object[]
        {
            new { scheduledAt = (DateTime?)null },
            new { scheduledAt = now.AddHours(1) },                     // dưới 2 giờ
            new { scheduledAt = Slot(15, 10) },                        // quá 14 ngày
            new { scheduledAt = Slot(1, 6, minute: 59) },              // trước 7:00
            new { scheduledAt = Slot(1, 21, minute: 1) },              // sau 21:00
            new { scheduledAt = "2030-01-01T10:00:00" },               // không có múi giờ
            new { scheduledAt = Slot(1, 10), note = new string('a', 501) },
        };
        foreach (var body in invalid)
            await AssertError(await Post(Book(s.Room), body, accessToken: s.Tenant), HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        Assert.Equal(HttpStatusCode.Created, (await Post(Book(s.Room), new { scheduledAt = Slot(1, 21) }, accessToken: s.Tenant)).StatusCode);
        // Giờ Việt Nam gửi kèm +07:00 cũng được.
        var local = new DateTimeOffset(DateTime.SpecifyKind(Slot(2, 7) + TimeSpan.FromHours(7), DateTimeKind.Unspecified), TimeSpan.FromHours(7));
        var other = await ApprovedRoom(s.Landlord, s.PropertyId);
        Assert.Equal(HttpStatusCode.Created, (await Post(Book(other), new { scheduledAt = local }, accessToken: s.Tenant)).StatusCode);
    }

    [Fact]
    public async Task Only_public_rooms_can_be_booked()
    {
        var s = await Setup();
        var pending = await CreateRoom(s.Landlord, s.PropertyId);
        await AssertError(await Post(Book(pending), new { scheduledAt = Slot(1, 10) }, accessToken: s.Tenant), HttpStatusCode.NotFound, "ROOM_NOT_FOUND");
        await Api.ExecuteAsync("update rooms set status = 'Rented' where id = @id", ("id", Guid.Parse(s.Room)));
        await AssertError(await Post(Book(s.Room), new { scheduledAt = Slot(1, 10) }, accessToken: s.Tenant), HttpStatusCode.NotFound, "ROOM_NOT_FOUND");
    }

    [Fact]
    public async Task One_active_viewing_per_room_and_at_most_five_pending()
    {
        var s = await Setup();
        var first = await Json(await Post(Book(s.Room), new { scheduledAt = Slot(1, 10) }, accessToken: s.Tenant));
        await AssertError(await Post(Book(s.Room), new { scheduledAt = Slot(2, 10) }, accessToken: s.Tenant), HttpStatusCode.Conflict, "APPOINTMENT_EXISTS");

        // Hủy thì đặt lại được.
        await Post($"/api/appointments/{first.GetProperty("id")}/cancel", new { reason = "Đổi lịch" }, accessToken: s.Tenant);
        Assert.Equal(HttpStatusCode.Created, (await Post(Book(s.Room), new { scheduledAt = Slot(2, 10) }, accessToken: s.Tenant)).StatusCode);

        for (var i = 0; i < 4; i++)
        {
            var room = await ApprovedRoom(s.Landlord, s.PropertyId);
            Assert.Equal(HttpStatusCode.Created, (await Post(Book(room), new { scheduledAt = Slot(3, 9 + i) }, accessToken: s.Tenant)).StatusCode);
        }

        var sixth = await ApprovedRoom(s.Landlord, s.PropertyId);
        await AssertError(await Post(Book(sixth), new { scheduledAt = Slot(4, 10) }, accessToken: s.Tenant),
            HttpStatusCode.Conflict, "TOO_MANY_PENDING_APPOINTMENTS");
    }

    [Fact]
    public async Task Landlord_confirms_or_rejects_with_a_reason()
    {
        var s = await Setup();
        var a = await BookAsync(s, Slot(1, 10));
        var b = await BookAsync(s, Slot(1, 11), await ApprovedRoom(s.Landlord, s.PropertyId));

        var otherLandlord = await Landlord();
        await AssertError(await Post($"/api/appointments/{a}/confirm", null, accessToken: otherLandlord), HttpStatusCode.NotFound, "APPOINTMENT_NOT_FOUND");
        Assert.Equal(HttpStatusCode.Forbidden, (await Post($"/api/appointments/{a}/confirm", null, accessToken: s.Tenant)).StatusCode);

        var confirmed = await Json(await Post($"/api/appointments/{a}/confirm", null, accessToken: s.Landlord));
        Assert.Equal("Confirmed", confirmed.GetProperty("status").GetString());
        Assert.NotEqual(JsonValueKind.Null, confirmed.GetProperty("confirmedAt").ValueKind);
        await AssertError(await Post($"/api/appointments/{a}/confirm", null, accessToken: s.Landlord), HttpStatusCode.Conflict, "APPOINTMENT_STATUS_INVALID");

        await AssertError(await Post($"/api/appointments/{b}/reject", new { reason = "" }, accessToken: s.Landlord), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        var rejected = await Json(await Post($"/api/appointments/{b}/reject", new { reason = "Phòng đã có người hẹn giờ này" }, accessToken: s.Landlord));
        Assert.Equal(("Rejected", "Phòng đã có người hẹn giờ này"), (rejected.GetProperty("status").GetString(), rejected.GetProperty("rejectReason").GetString()));

        var seen = await Json(await Send(HttpMethod.Get, $"/api/appointments/{b}", null, s.Tenant));
        Assert.Equal("Rejected", seen.GetProperty("status").GetString());
        await AssertError(await Send(HttpMethod.Get, $"/api/appointments/{b}", null, AccessOf(await CreateVerifiedAccount(NewEmail()))),
            HttpStatusCode.NotFound, "APPOINTMENT_NOT_FOUND");
    }

    [Fact]
    public async Task Either_side_cancels_before_the_viewing_with_a_reason()
    {
        var s = await Setup();
        var a = await BookAsync(s, Slot(1, 10));
        await Post($"/api/appointments/{a}/confirm", null, accessToken: s.Landlord);

        await AssertError(await Post($"/api/appointments/{a}/cancel", new { reason = " " }, accessToken: s.Tenant), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        var cancelled = await Json(await Post($"/api/appointments/{a}/cancel", new { reason = "Bận đột xuất" }, accessToken: s.Tenant));
        Assert.Equal("Cancelled", cancelled.GetProperty("status").GetString());
        Assert.Equal(s.TenantId, cancelled.GetProperty("cancelledById").GetGuid());

        var b = await BookAsync(s, Slot(2, 10));
        var byLandlord = await Json(await Post($"/api/appointments/{b}/cancel", new { reason = "Phòng vừa cho thuê" }, accessToken: s.Landlord));
        Assert.Equal(s.LandlordId, byLandlord.GetProperty("cancelledById").GetGuid());

        // Quá giờ hẹn thì không hủy được nữa.
        var c = await BookAsync(s, Slot(3, 10));
        await Post($"/api/appointments/{c}/confirm", null, accessToken: s.Landlord);
        await Api.ExecuteAsync("update appointments set scheduled_at = @t where id = @id",
            ("t", Api.Time.GetUtcNow().UtcDateTime.AddMinutes(-10)), ("id", Guid.Parse(c)));
        await AssertError(await Post($"/api/appointments/{c}/cancel", new { reason = "Muộn" }, accessToken: s.Tenant), HttpStatusCode.Conflict, "APPOINTMENT_STARTED");
    }

    [Fact]
    public async Task Lists_filter_by_status_and_week()
    {
        var s = await Setup();
        var a = await BookAsync(s, Slot(1, 10));
        var b = await BookAsync(s, Slot(9, 10), await ApprovedRoom(s.Landlord, s.PropertyId));
        await Post($"/api/appointments/{a}/confirm", null, accessToken: s.Landlord);

        var mine = await Json(await Send(HttpMethod.Get, "/api/users/me/appointments", null, s.Tenant));
        Assert.Equal([b, a], mine.EnumerateArray().Select(x => x.GetProperty("id").GetString()!).ToArray());
        var pending = await Json(await Send(HttpMethod.Get, "/api/users/me/appointments?status=pending", null, s.Tenant));
        Assert.Equal(b, Assert.Single(pending.EnumerateArray()).GetProperty("id").GetString());

        var from = Uri.EscapeDataString(Slot(0, 0).ToString("O"));
        var to = Uri.EscapeDataString(Slot(7, 0).ToString("O"));
        var week = await Json(await Send(HttpMethod.Get, $"/api/landlord/appointments?from={from}&to={to}", null, s.Landlord));
        Assert.Equal(a, Assert.Single(week.EnumerateArray()).GetProperty("id").GetString());

        var tooLong = Uri.EscapeDataString(Slot(40, 0).ToString("O"));
        await AssertError(await Send(HttpMethod.Get, $"/api/landlord/appointments?from={from}&to={tooLong}", null, s.Landlord),
            HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        await AssertError(await Send(HttpMethod.Get, "/api/users/me/appointments?status=Done", null, s.Tenant), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, "/api/landlord/appointments", null, s.Tenant)).StatusCode);
    }

    [Fact]
    public async Task Job_expires_unconfirmed_and_completes_past_viewings()
    {
        var s = await Setup();
        var pending = await BookAsync(s, Slot(1, 10));
        var done = await BookAsync(s, Slot(1, 11), await ApprovedRoom(s.Landlord, s.PropertyId));
        var recent = await BookAsync(s, Slot(1, 12), await ApprovedRoom(s.Landlord, s.PropertyId));
        foreach (var id in new[] { done, recent }) await Post($"/api/appointments/{id}/confirm", null, accessToken: s.Landlord);

        var now = Api.Time.GetUtcNow().UtcDateTime;
        await Move(pending, now.AddMinutes(-1));
        await Move(done, now.AddHours(-2).AddMinutes(-1));
        await Move(recent, now.AddHours(-1));
        await Api.Services.GetRequiredService<AppointmentStatusJob>().RunOnceAsync(CancellationToken.None);

        Assert.Equal("Expired", await Status(pending));
        Assert.Equal("Completed", await Status(done));
        Assert.Equal("Confirmed", await Status(recent));

        // Chủ trọ xác nhận lịch chờ đã qua giờ trước khi job chạy: thành Hết hạn.
        var late = await BookAsync(s, Slot(2, 10), await ApprovedRoom(s.Landlord, s.PropertyId));
        await Move(late, now.AddMinutes(-5));
        await AssertError(await Post($"/api/appointments/{late}/confirm", null, accessToken: s.Landlord), HttpStatusCode.Conflict, "APPOINTMENT_EXPIRED");
        Assert.Equal("Expired", await Status(late));

        Task Move(string id, DateTime at) => Api.ExecuteAsync("update appointments set scheduled_at = @t where id = @id", ("t", at), ("id", Guid.Parse(id)));
    }

    // ---------- Helpers ----------

    private sealed record Scene(string Tenant, Guid TenantId, string Landlord, Guid LandlordId, string PropertyId, string Room);

    private async Task<Scene> Setup()
    {
        var (wardId, _) = await CreateWard();
        var landlordEmail = NewEmail();
        var landlord = AccessOf(await CreateVerifiedAccount(landlordEmail, NewPhone(), "Landlord"));
        var propertyId = await CreateProperty(landlord, wardId);
        var tenantEmail = NewEmail();
        var tenant = AccessOf(await CreateVerifiedAccount(tenantEmail));
        return new Scene(tenant, await UserId(tenantEmail), landlord, await UserId(landlordEmail), propertyId,
            await ApprovedRoom(landlord, propertyId));
    }

    private Task<Guid> UserId(string email) => Api.ScalarAsync<Guid>("select id from users where email = @e", ("e", email));

    private async Task<string> ApprovedRoom(string landlord, string propertyId)
    {
        var id = await CreateRoom(landlord, propertyId);
        await Approve(id);
        return id;
    }

    private static string Book(string roomId) => $"/api/rooms/{roomId}/appointments";

    private async Task<string> BookAsync(Scene s, DateTime at, string? roomId = null)
    {
        var res = await Post(Book(roomId ?? s.Room), new { scheduledAt = at }, accessToken: s.Tenant);
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        return (await Json(res)).GetProperty("id").GetString()!;
    }

    /// <summary>Giờ hẹn hợp lệ: <paramref name="days"/> ngày sau (theo lịch Việt Nam) lúc <paramref name="hour"/>:<paramref name="minute"/> giờ Việt Nam, đổi về UTC.</summary>
    private DateTime Slot(int days, int hour, int minute = 0, int seconds = 0)
    {
        var vnToday = (Api.Time.GetUtcNow().UtcDateTime + TimeSpan.FromHours(7)).Date;
        return DateTime.SpecifyKind(vnToday.AddDays(days).AddHours(hour).AddMinutes(minute).AddSeconds(seconds) - TimeSpan.FromHours(7), DateTimeKind.Utc);
    }

    private Task<string?> Status(string id) => Api.ScalarAsync<string>("select status from appointments where id = @id", ("id", Guid.Parse(id)));
}
