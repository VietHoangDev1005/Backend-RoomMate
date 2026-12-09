using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RoomMate.Presentation.BackgroundServices;
using RoomMate.Tests.Infrastructure;

namespace RoomMate.Tests;

public sealed class ListingTests(ApiFactory api) : ApiTestBase(api)
{
    private const string Properties = "/api/landlord/properties";
    private const string Rooms = "/api/landlord/rooms";

    // ---------- Danh mục ----------

    [Fact]
    public async Task Catalog_is_public()
    {
        var (wardId, province) = await CreateWard();

        var provincesRes = await Client.GetAsync("/api/locations/provinces");
        Assert.True(provincesRes.IsSuccessStatusCode, await provincesRes.Content.ReadAsStringAsync());
        var provinces = await Json(provincesRes);
        Assert.Contains(provinces.EnumerateArray(), p => p.GetProperty("code").GetString() == province);

        var wards = await Json(await Client.GetAsync($"/api/locations/provinces/{province}/wards"));
        Assert.Equal(wardId, Assert.Single(wards.EnumerateArray()).GetProperty("id").GetInt32());

        var amenities = await Json(await Client.GetAsync("/api/amenities"));
        Assert.True(amenities.GetArrayLength() > 0);
    }

    // ---------- Dãy trọ ----------

    [Fact]
    public async Task Only_landlords_with_a_complete_profile_can_post()
    {
        var (wardId, _) = await CreateWard();
        var tenant = AccessOf(await CreateVerifiedAccount(NewEmail()));
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(Properties, PropertyBody(wardId), accessToken: tenant)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(Properties, PropertyBody(wardId))).StatusCode);

        // BR-10: chủ trọ chưa xác minh email bị chặn (database đã bắt buộc chủ trọ có số điện thoại).
        var email = NewEmail();
        var landlord = AccessOf(await CreateVerifiedAccount(email, NewPhone(), "Landlord"));
        await Api.ExecuteAsync("update users set is_verified = false where email = @e", ("e", email));
        await AssertError(await Post(Properties, PropertyBody(wardId), accessToken: landlord), HttpStatusCode.Forbidden, "PROFILE_INCOMPLETE");
    }

    [Fact]
    public async Task Property_is_validated_and_owned_by_its_landlord()
    {
        var (wardId, _) = await CreateWard();
        var token = await Landlord();

        var bad = await AssertError(await Post(Properties, PropertyBody(wardId, latitude: 35.6, electricity: 12_000, curfew: "11pm"), accessToken: token),
            HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        var errors = bad.GetProperty("errors");
        Assert.True(errors.TryGetProperty("location", out _));
        Assert.True(errors.TryGetProperty("electricityPrice", out _));
        Assert.True(errors.TryGetProperty("curfewTime", out _));

        await AssertError(await Post(Properties, PropertyBody(int.MaxValue), accessToken: token), HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        var created = await Post(Properties, PropertyBody(wardId), accessToken: token);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var property = await Json(created);
        Assert.Equal("23:00", property.GetProperty("curfewTime").GetString());
        Assert.Equal(10.7726, property.GetProperty("latitude").GetDouble());
        var id = property.GetProperty("id").GetString();

        var list = await Json(await Send(HttpMethod.Get, Properties, null, token));
        Assert.Single(list.EnumerateArray());

        // Chủ trọ khác không thấy, không sửa, không xóa được.
        var other = await Landlord();
        await AssertError(await Send(HttpMethod.Get, $"{Properties}/{id}", null, other), HttpStatusCode.NotFound, "PROPERTY_NOT_FOUND");
        await AssertError(await Send(HttpMethod.Put, $"{Properties}/{id}", PropertyBody(wardId), other), HttpStatusCode.NotFound, "PROPERTY_NOT_FOUND");
        await AssertError(await Send(HttpMethod.Delete, $"{Properties}/{id}", null, other), HttpStatusCode.NotFound, "PROPERTY_NOT_FOUND");
    }

    [Fact]
    public async Task Changing_the_address_sends_approved_rooms_back_to_review_but_fees_do_not()
    {
        var (wardId, _) = await CreateWard();
        var token = await Landlord();
        var propertyId = await CreateProperty(token, wardId);
        var roomId = await CreateRoom(token, propertyId);
        await Approve(roomId);
        // Giả lập dãy trọ đã có thời gian đi tới một cơ sở trường (dòng do job OpenRouteService ghi).
        await Api.ExecuteAsync("""
            insert into property_campus_travel (property_id, campus_id, straight_line_meters, walk_seconds, computed_at)
            select @p, id, 500, 400, now() from campuses limit 1
            on conflict (property_id, campus_id) do update set walk_seconds = 400, computed_at = now()
            """, ("p", Guid.Parse(propertyId)));
        await Api.ExecuteAsync("update properties set travel_times_computed_at = now() where id = @p", ("p", Guid.Parse(propertyId)));

        var fees = await Send(HttpMethod.Put, $"{Properties}/{propertyId}", PropertyBody(wardId, electricity: 4_000), token);
        Assert.Equal(HttpStatusCode.OK, fees.StatusCode);
        Assert.Equal("Approved", await ApprovalOf(roomId));

        var moved = await Send(HttpMethod.Put, $"{Properties}/{propertyId}", PropertyBody(wardId, latitude: 10.80), token);
        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        Assert.Equal("PendingReview", await ApprovalOf(roomId));
        // BR-22: dời vị trí thì thời gian đi cũ bị xóa, khoảng cách chim bay tính lại ngay, dãy trọ chờ job tính thời gian đi.
        Assert.Equal(0, await Api.ScalarAsync<long>("select count(*) from property_campus_travel where property_id = @p and walk_seconds is not null",
            ("p", Guid.Parse(propertyId))));
        Assert.Null(await Api.ScalarAsync<DateTime?>("select travel_times_computed_at from properties where id = @p", ("p", Guid.Parse(propertyId))));
    }

    // ---------- Phòng ----------

    [Fact]
    public async Task Room_is_validated_and_starts_pending_review()
    {
        var (wardId, _) = await CreateWard();
        var token = await Landlord();
        var propertyId = await CreateProperty(token, wardId);
        var url = $"{Properties}/{propertyId}/rooms";

        var phone = await AssertError(await Post(url, RoomBody(description: Description + " Gọi 0912 345 678 nhé."), accessToken: token),
            HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        Assert.True(phone.GetProperty("errors").TryGetProperty("description", out _));
        await AssertError(await Post(url, RoomBody(description: Description + " Xem thêm tại zalo.me/abc"), accessToken: token),
            HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        var many = await AssertError(await Post(url, RoomBody(images: 2, deposit: 10_000_000), accessToken: token),
            HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        Assert.True(many.GetProperty("errors").TryGetProperty("images", out _));
        Assert.True(many.GetProperty("errors").TryGetProperty("deposit", out _));
        await AssertError(await Post(url, RoomBody(status: "AvailableSoon"), accessToken: token), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        await AssertError(await Post(url, RoomBody(amenityIds: [int.MaxValue]), accessToken: token), HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        var res = await Post(url, RoomBody(), accessToken: token);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var room = await Json(res);
        Assert.Equal("PendingReview", room.GetProperty("approvalStatus").GetString());
        Assert.Equal("Available", room.GetProperty("status").GetString());
        Assert.Equal(3, room.GetProperty("images").GetArrayLength());
        Assert.Equal("https://res.cloudinary.com/demo/image/upload/p0.jpg", room.GetProperty("images")[0].GetProperty("url").GetString());

        var other = await Landlord();
        await AssertError(await Send(HttpMethod.Get, $"{Rooms}/{room.GetProperty("id")}", null, other), HttpStatusCode.NotFound, "ROOM_NOT_FOUND");
    }

    [Fact]
    public async Task Editing_key_fields_needs_review_again_and_rejected_rooms_are_resubmitted()
    {
        var (wardId, _) = await CreateWard();
        var token = await Landlord();
        var propertyId = await CreateProperty(token, wardId);
        var roomId = await CreateRoom(token, propertyId);
        await Approve(roomId);

        // BR-11: tiện ích không cần duyệt lại; giá thuê thì có.
        var amenity = (await Json(await Client.GetAsync("/api/amenities")))[0].GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Put, $"{Rooms}/{roomId}", RoomBody(amenityIds: [amenity]), token)).StatusCode);
        Assert.Equal("Approved", await ApprovalOf(roomId));
        var edited = await Json(await Send(HttpMethod.Put, $"{Rooms}/{roomId}", RoomBody(amenityIds: [amenity], rent: 3_000_000), token));
        Assert.Equal("PendingReview", edited.GetProperty("approvalStatus").GetString());

        await Api.ExecuteAsync("""
            update rooms set approval_status = 'Rejected', rejection_reasons = '{WrongPhotos}', rejection_note = 'Blurry' where id = @id
            """, ("id", Guid.Parse(roomId)));
        var resubmitted = await Json(await Send(HttpMethod.Put, $"{Rooms}/{roomId}", RoomBody(), token));
        Assert.Equal("PendingReview", resubmitted.GetProperty("approvalStatus").GetString());
        Assert.Equal(0, resubmitted.GetProperty("rejectionReasons").GetArrayLength());

        var filtered = await Json(await Send(HttpMethod.Get, $"{Rooms}?approvalStatus=pendingreview&propertyId={propertyId}", null, token));
        Assert.Single(filtered.EnumerateArray());
        await AssertError(await Send(HttpMethod.Get, $"{Rooms}?status=Draft", null, token), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    [Fact]
    public async Task Room_codes_are_unique_within_a_property()
    {
        var (wardId, _) = await CreateWard();
        var token = await Landlord();
        var propertyId = await CreateProperty(token, wardId);
        var url = $"{Properties}/{propertyId}/rooms";
        var first = (await Json(await Post(url, RoomBody(roomCode: "P101"), accessToken: token))).GetProperty("id").GetString()!;

        // BR-12: trùng mã trong cùng dãy, kể cả khác hoa thường và có khoảng trắng thừa.
        foreach (var code in new[] { "P101", "p101", "  P101 " })
        {
            var error = await AssertError(await Post(url, RoomBody(roomCode: code), accessToken: token), HttpStatusCode.Conflict, "ROOM_CODE_TAKEN");
            Assert.True(error.GetProperty("errors").TryGetProperty("roomCode", out _), error.ToString());
        }

        // Phòng khác trong dãy không đổi sang mã đã có; phòng đang sửa giữ nguyên mã của mình thì được.
        var second = (await Json(await Post(url, RoomBody(roomCode: "P102"), accessToken: token))).GetProperty("id").GetString()!;
        await AssertError(await Send(HttpMethod.Put, $"{Rooms}/{second}", RoomBody(roomCode: "p101"), token), HttpStatusCode.Conflict, "ROOM_CODE_TAKEN");
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Put, $"{Rooms}/{first}", RoomBody(roomCode: "P101", rent: 2_600_000), token)).StatusCode);

        // Dãy khác, phòng không có mã, và mã của phòng đã xóa thì dùng lại được.
        var otherProperty = await CreateProperty(token, wardId);
        Assert.Equal(HttpStatusCode.Created, (await Post($"{Properties}/{otherProperty}/rooms", RoomBody(roomCode: "P101"), accessToken: token)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Post(url, RoomBody(roomCode: ""), accessToken: token)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Post(url, RoomBody(roomCode: "  "), accessToken: token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Delete, $"{Rooms}/{first}", null, token)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Post(url, RoomBody(roomCode: "P101"), accessToken: token)).StatusCode);

        // Database cũng chặn (hai request chạy song song cùng qua được bước kiểm tra trong API).
        var insert = () => Api.ExecuteAsync("""
            insert into rooms (property_id, title, room_code, room_type, area_m2, max_occupants, gender_restriction, monthly_rent, deposit,
                               description, images, status, approval_status)
            select property_id, title, 'p102', room_type, area_m2, max_occupants, gender_restriction, monthly_rent, deposit,
                   description, images, status, approval_status
            from rooms where id = @id
            """, ("id", Guid.Parse(second)));
        var dbError = await Assert.ThrowsAnyAsync<Exception>(insert);
        Assert.Contains("ux_rooms_property_room_code", dbError.Message);
    }

    [Fact]
    public async Task Status_changes_follow_the_rules()
    {
        var (wardId, _) = await CreateWard();
        var token = await Landlord();
        var propertyId = await CreateProperty(token, wardId);
        var roomId = await CreateRoom(token, propertyId);
        var status = $"{Rooms}/{roomId}/status";
        var today = DateOnly.FromDateTime(Api.Time.GetUtcNow().UtcDateTime.AddHours(7));

        await AssertError(await Send(HttpMethod.Patch, status, new { status = "AvailableSoon" }, token), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        await AssertError(await Send(HttpMethod.Patch, status, new { status = "AvailableSoon", availableFrom = today.AddDays(61) }, token),
            HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        var soon = await Json(await Send(HttpMethod.Patch, status, new { status = "AvailableSoon", availableFrom = today.AddDays(60) }, token));
        Assert.Equal(today.AddDays(60).ToString("yyyy-MM-dd"), soon.GetProperty("availableFrom").GetString());

        // BR-14, BR-17: phòng có lượt thuê đang hoạt động không mở lại, không xóa được (kể cả xóa cả dãy).
        await CreateActiveTenancy(roomId);
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Patch, status, new { status = "Rented" }, token)).StatusCode);
        await AssertError(await Send(HttpMethod.Patch, status, new { status = "Available" }, token), HttpStatusCode.Conflict, "ACTIVE_TENANCY");
        await AssertError(await Post($"{Rooms}/{roomId}/confirm-available", null, accessToken: token), HttpStatusCode.Conflict, "ACTIVE_TENANCY");
        await AssertError(await Send(HttpMethod.Delete, $"{Rooms}/{roomId}", null, token), HttpStatusCode.Conflict, "ACTIVE_TENANCY");
        await AssertError(await Send(HttpMethod.Delete, $"{Properties}/{propertyId}", null, token), HttpStatusCode.Conflict, "ACTIVE_TENANCY");
    }

    [Fact]
    public async Task Confirming_shows_an_auto_hidden_room_again_and_deleting_is_soft()
    {
        var (wardId, _) = await CreateWard();
        var token = await Landlord();
        var propertyId = await CreateProperty(token, wardId);
        var roomId = await CreateRoom(token, propertyId);
        await Approve(roomId);
        await Api.ExecuteAsync("update rooms set status = 'Hidden', last_confirmed_at = now() - interval '50 days' where id = @id",
            ("id", Guid.Parse(roomId)));

        var confirmed = await Json(await Post($"{Rooms}/{roomId}/confirm-available", null, accessToken: token));
        Assert.Equal("Available", confirmed.GetProperty("status").GetString());
        Assert.Equal("Approved", confirmed.GetProperty("approvalStatus").GetString());
        Assert.True(confirmed.GetProperty("lastConfirmedAt").GetDateTime() > Api.Time.GetUtcNow().UtcDateTime.AddMinutes(-1));

        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Delete, $"{Properties}/{propertyId}", null, token)).StatusCode);
        await AssertError(await Send(HttpMethod.Get, $"{Rooms}/{roomId}", null, token), HttpStatusCode.NotFound, "ROOM_NOT_FOUND");
        Assert.Equal(1, await Api.ScalarAsync<long>("select count(*) from rooms where id = @id and deleted_at is not null", ("id", Guid.Parse(roomId))));
    }

    [Fact]
    public async Task Maintenance_job_opens_due_rooms_and_hides_stale_ones()
    {
        var (wardId, _) = await CreateWard();
        var token = await Landlord();
        var propertyId = await CreateProperty(token, wardId);
        var due = Guid.Parse(await CreateRoom(token, propertyId));
        var stale = Guid.Parse(await CreateRoom(token, propertyId));
        var fresh = Guid.Parse(await CreateRoom(token, propertyId));
        var now = Api.Time.GetUtcNow().UtcDateTime;
        await Api.ExecuteAsync("""
            update rooms set status = 'AvailableSoon', available_from = @today where id = @due;
            update rooms set approval_status = 'Approved', last_confirmed_at = @old where id = @stale;
            update rooms set approval_status = 'Approved', last_confirmed_at = @recent where id = @fresh;
            """, ("today", DateOnly.FromDateTime(now.AddHours(7))), ("due", due), ("stale", stale), ("old", now.AddDays(-46)),
            ("fresh", fresh), ("recent", now.AddDays(-44)));

        await Api.Services.GetRequiredService<ListingMaintenanceJob>().RunOnceAsync(CancellationToken.None);

        Assert.Equal("Available", await StatusOf(due));
        Assert.Equal("Hidden", await StatusOf(stale));
        Assert.Equal("Available", await StatusOf(fresh));
    }
}
