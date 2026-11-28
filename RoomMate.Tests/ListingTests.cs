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
        await Api.ExecuteAsync("""
            insert into property_campus_travel (property_id, campus_id, straight_line_meters)
            select @p, id, 500 from campuses limit 1
            """, ("p", Guid.Parse(propertyId)));

        var fees = await Send(HttpMethod.Put, $"{Properties}/{propertyId}", PropertyBody(wardId, electricity: 4_000), token);
        Assert.Equal(HttpStatusCode.OK, fees.StatusCode);
        Assert.Equal("Approved", await ApprovalOf(roomId));

        var moved = await Send(HttpMethod.Put, $"{Properties}/{propertyId}", PropertyBody(wardId, latitude: 10.80), token);
        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        Assert.Equal("PendingReview", await ApprovalOf(roomId));
        Assert.Equal(0, await Api.ScalarAsync<long>("select count(*) from property_campus_travel where property_id = @p", ("p", Guid.Parse(propertyId))));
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

        Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Delete, $"{Properties}/{propertyId}", null, token)).StatusCode);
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

    // ---------- Helpers ----------

    private const string Description =
        "Phòng rộng rãi, thoáng mát, có cửa sổ lớn, gần chợ và trường đại học, an ninh tốt, giờ giấc tự do.";

    private static object PropertyBody(int wardId, double latitude = 10.7726, long electricity = 3_500, string? curfew = "23:00") => new
    {
        name = "Nhà trọ Hoa Sen",
        addressLine = "12 Lý Thường Kiệt",
        wardId,
        latitude,
        longitude = 106.6576,
        electricityPrice = electricity,
        waterPrice = 100_000,
        waterBillingType = "PerPerson",
        internetFee = 100_000,
        internetBillingType = "PerRoom",
        trashFee = 20_000,
        trashBillingType = "PerRoom",
        parkingFee = 0,
        parkingBillingType = "PerPerson",
        curfewTime = curfew,
        sharedWithLandlord = false,
        allowPets = true,
    };

    private static object RoomBody(string description = Description, int images = 3, long rent = 2_500_000, long deposit = 2_500_000,
        string? status = null, int[]? amenityIds = null) => new
    {
        title = "Phòng trọ 20m² gần Bách khoa",
        roomCode = "A101",
        roomType = "BoardingRoom",
        areaM2 = 20.5m,
        floor = 1,
        maxOccupants = 2,
        genderRestriction = "Any",
        monthlyRent = rent,
        deposit,
        description,
        images = Enumerable.Range(0, images).Select(i => new { publicId = $"room/p{i}", url = $"https://res.cloudinary.com/demo/image/upload/p{i}.jpg" }),
        amenityIds = amenityIds ?? [],
        status,
    };

    private async Task<string> Landlord() => AccessOf(await CreateVerifiedAccount(NewEmail(), NewPhone(), "Landlord"));

    private async Task<string> CreateProperty(string token, int wardId)
    {
        var res = await Post(Properties, PropertyBody(wardId), accessToken: token);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await Json(res)).GetProperty("id").GetString()!;
    }

    private async Task<string> CreateRoom(string token, string propertyId)
    {
        var res = await Post($"{Properties}/{propertyId}/rooms", RoomBody(), accessToken: token);
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        return (await Json(res)).GetProperty("id").GetString()!;
    }

    private Task Approve(string roomId) =>
        Api.ExecuteAsync("update rooms set approval_status = 'Approved', reviewed_at = now() where id = @id", ("id", Guid.Parse(roomId)));

    private Task<string?> ApprovalOf(string roomId) =>
        Api.ScalarAsync<string>("select approval_status from rooms where id = @id", ("id", Guid.Parse(roomId)));

    private Task<string?> StatusOf(Guid roomId) => Api.ScalarAsync<string>("select status from rooms where id = @id", ("id", roomId));

    private Task CreateActiveTenancy(string roomId) => Api.ExecuteAsync("""
        insert into tenancies (room_id, landlord_id, created_by_id, display_name, start_date, monthly_rent, billing_day)
        select r.id, p.landlord_id, p.landlord_id, 'Phòng A101', current_date, 2500000, 5
        from rooms r join properties p on p.id = r.property_id where r.id = @id
        """, ("id", Guid.Parse(roomId)));

    /// <summary>Mỗi test một tỉnh và một xã/phường riêng (bảng wards của database test trống).</summary>
    private async Task<(int WardId, string Province)> CreateWard()
    {
        var wardId = Random.Shared.Next(100_000, 900_000);
        var province = "P" + wardId;
        await Api.ExecuteAsync("""
            insert into wards (id, code, name, kind, province_code, province_name, province_kind)
            values (@w, @c, 'Phường Thử', 'Ward', @p, 'Tỉnh Thử ' || @p, 'Province')
            """, ("w", wardId), ("c", "L" + wardId), ("p", province));
        return (wardId, province);
    }
}
