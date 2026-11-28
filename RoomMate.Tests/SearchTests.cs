using System.Net;
using System.Text.Json;
using RoomMate.Tests.Infrastructure;

namespace RoomMate.Tests;

public sealed class SearchTests(ApiFactory api) : ApiTestBase(api)
{
    // ---------- BR-20: chỉ tin hiển thị công khai ----------

    [Fact]
    public async Task Search_returns_only_publicly_visible_rooms()
    {
        var (province, landlord, propertyId) = await Setup();
        var visible = await ApprovedRoom(landlord, propertyId);
        var soon = await ApprovedRoom(landlord, propertyId);
        var pending = await CreateRoom(landlord, propertyId);
        var hidden = await ApprovedRoom(landlord, propertyId);
        var rented = await ApprovedRoom(landlord, propertyId);
        var deleted = await ApprovedRoom(landlord, propertyId);
        await Sql("update rooms set status = 'AvailableSoon', available_from = current_date + 10 where id = @id", soon);
        await Sql("update rooms set status = 'Hidden' where id = @id", hidden);
        await Sql("update rooms set status = 'Rented' where id = @id", rented);
        await Sql("update rooms set deleted_at = now() where id = @id", deleted);

        Assert.Equal(new[] { visible, soon }.Order(), await Ids($"provinceCode={province}"));

        // Chủ trọ bị khóa: mọi tin của họ biến mất.
        await Api.ExecuteAsync("update users set status = 'Locked', lock_reason = 'Spam' where id = (select landlord_id from properties where id = @p)",
            ("p", Guid.Parse(propertyId)));
        Assert.Empty(await Ids($"provinceCode={province}"));
        _ = pending;
    }

    // ---------- FR-SRCH-01: từ khóa không dấu ----------

    [Fact]
    public async Task Keywords_match_without_accents_and_by_prefix()
    {
        var (province, landlord, propertyId) = await Setup();
        var room = await ApprovedRoom(landlord, propertyId);

        foreach (var q in new[] { "phong tro bach khoa", "PHÒNG Bách", "bach kho", "ly thuong kiet", "hoa sen", "phuong thu" })
            Assert.Equal([room], await Ids($"provinceCode={province}&q={Uri.EscapeDataString(q)}"));
        Assert.Empty(await Ids($"provinceCode={province}&q=bach+khoa+zzz"));

        // Ký tự đặc biệt của tsquery không gây lỗi.
        Assert.Equal([room], await Ids($"provinceCode={province}&q={Uri.EscapeDataString("bách & | ! : * ' ( khoa")}"));
        Assert.Equal([room], await Ids($"provinceCode={province}&q={Uri.EscapeDataString("!!!")}"));
    }

    // ---------- FR-SRCH-02, 04: bộ lọc ----------

    [Fact]
    public async Task Filters_narrow_the_results()
    {
        var (province, landlord, propertyId) = await Setup();
        var cheap = await ApprovedRoom(landlord, propertyId, rent: 1_500_000);
        var mid = await ApprovedRoom(landlord, propertyId, rent: 3_000_000);
        var big = await ApprovedRoom(landlord, propertyId, rent: 6_000_000);
        await Sql("update rooms set area_m2 = 15, room_type = 'Dormitory', max_occupants = 6, gender_restriction = 'Female' where id = @id", cheap);
        await Sql("update rooms set area_m2 = 25, amenity_ids = '{1,2,3}' where id = @id", mid);
        await Sql("update rooms set area_m2 = 45, room_type = 'MiniApartment', amenity_ids = '{1}' where id = @id", big);
        var p = $"provinceCode={province}";

        Assert.Equal(new[] { cheap, mid }.Order(), await Ids($"{p}&maxRent=3000000"));
        Assert.Equal([mid], await Ids($"{p}&minRent=2000000&maxRent=4000000"));
        Assert.Equal(new[] { mid, big }.Order(), await Ids($"{p}&minArea=20"));
        Assert.Equal(new[] { cheap, big }.Order(), await Ids($"{p}&roomTypes=Dormitory&roomTypes=miniapartment"));
        Assert.Equal([mid], await Ids($"{p}&amenityIds=1&amenityIds=3"));
        Assert.Equal([cheap], await Ids($"{p}&occupants=5"));
        Assert.Equal(new[] { mid, big }.Order(), await Ids($"{p}&gender=Male"));
        Assert.Equal(new[] { cheap, mid, big }.Order(), await Ids($"{p}&gender=Female"));

        var (wardId, _) = await CreateWard();
        var other = await ApprovedRoom(landlord, await CreateProperty(landlord, wardId));
        Assert.Equal([other], await Ids($"wardId={wardId}"));

        // Giờ giấc tự do, không chung chủ, cho nuôi thú cưng: thuộc tính của dãy trọ.
        Assert.Empty(await Ids($"{p}&noCurfew=true"));
        await Api.ExecuteAsync("update properties set curfew_time = null, shared_with_landlord = true, allow_pets = false where id = @id",
            ("id", Guid.Parse(propertyId)));
        Assert.Equal(3, (await Ids($"{p}&noCurfew=true")).Length);
        Assert.Empty(await Ids($"{p}&notSharedWithLandlord=true"));
        Assert.Empty(await Ids($"{p}&allowPets=true"));
    }

    [Fact]
    public async Task Invalid_filters_are_rejected()
    {
        foreach (var query in new[] { "sort=nearest", "minRent=5&maxRent=1", "roomTypes=Castle", "gender=Other", "occupants=11", "page=0" })
            await AssertError(await Client.GetAsync($"/api/rooms?{query}"), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    // ---------- FR-SRCH-05, BR-21, BR-92: sắp xếp, phân trang ----------

    [Fact]
    public async Task Sorting_and_paging_follow_the_rules()
    {
        var (province, landlord, propertyId) = await Setup();
        var a = await ApprovedRoom(landlord, propertyId, rent: 2_000_000);
        var b = await ApprovedRoom(landlord, propertyId, rent: 4_000_000);
        var c = await ApprovedRoom(landlord, propertyId, rent: 3_000_000);
        var p = $"provinceCode={province}";

        Assert.Equal([a, c, b], await Ids($"{p}&sort=price_asc", sorted: false));
        Assert.Equal([b, c, a], await Ids($"{p}&sort=price_desc", sorted: false));

        // Đánh giá: phòng có từ 3 đánh giá đứng trước phòng điểm cao nhưng ít đánh giá.
        await Sql("update rooms set rating_average = 5.0, rating_count = 1 where id = @id", a);
        await Sql("update rooms set rating_average = 4.2, rating_count = 3 where id = @id", b);
        await Sql("update rooms set rating_average = 4.8, rating_count = 10 where id = @id", c);
        Assert.Equal([c, b, a], await Ids($"{p}&sort=rating", sorted: false));

        // Mặc định: tin đang đẩy đứng trước (nhãn Nổi bật), còn lại mới cập nhật trước.
        await Sql("update rooms set boost_started_at = now() - interval '1 day', boost_ends_at = now() + interval '2 days' where id = @id", a);
        var page = await Json(await Client.GetAsync($"/api/rooms?{p}"));
        Assert.Equal(a, page.GetProperty("items")[0].GetProperty("id").GetString());
        Assert.True(page.GetProperty("items")[0].GetProperty("isFeatured").GetBoolean());
        Assert.False(page.GetProperty("items")[1].GetProperty("isFeatured").GetBoolean());

        // 20 kết quả mỗi trang.
        await Api.ExecuteAsync("""
            insert into rooms (property_id, title, room_type, area_m2, max_occupants, gender_restriction, monthly_rent, deposit,
                               description, images, status, approval_status)
            select property_id, title, room_type, area_m2, max_occupants, gender_restriction, monthly_rent, deposit,
                   description, images, 'Available', 'Approved'
            from rooms, generate_series(1, 20) where id = @id
            """, ("id", Guid.Parse(b)));
        var first = await Json(await Client.GetAsync($"/api/rooms?{p}"));
        Assert.Equal((23, 20), (first.GetProperty("totalCount").GetInt32(), first.GetProperty("items").GetArrayLength()));
        Assert.Equal(3, (await Json(await Client.GetAsync($"/api/rooms?{p}&page=2"))).GetProperty("items").GetArrayLength());
    }

    // ---------- FR-SRCH-07, BR-26: trang chi tiết, lượt xem ----------

    [Fact]
    public async Task Detail_shows_public_information_and_counts_views_once_a_day()
    {
        var (_, landlord, propertyId) = await Setup();
        var room = await ApprovedRoom(landlord, propertyId);
        await Sql("update rooms set amenity_ids = '{1,2}' where id = @id", room);
        var campusId = Guid.NewGuid();
        await Api.ExecuteAsync("""
            insert into campuses (id, school_name, school_short_name, name, address, ward_id, location)
            select @c, 'Đại học Thử', 'DHT', 'Cơ sở 1', '1 Đường A', ward_id, location from properties where id = @p;
            insert into property_campus_travel (property_id, campus_id, straight_line_meters, walk_seconds) values (@p, @c, 850, 690);
            """, ("c", campusId), ("p", Guid.Parse(propertyId)));

        var res = await Client.GetAsync($"/api/rooms/{room}");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var detail = await Json(res);
        Assert.DoesNotContain("phone", (await res.Content.ReadAsStringAsync()).ToLowerInvariant());
        Assert.Equal(2, detail.GetProperty("amenities").GetArrayLength());
        Assert.Equal("23:00", detail.GetProperty("property").GetProperty("curfewTime").GetString());
        Assert.Equal(1, detail.GetProperty("landlord").GetProperty("activeListings").GetInt32());
        // Dãy trọ có thể có thêm cơ sở trường của test khác trong 10 km; chỉ xét cơ sở của test này.
        var travel = Assert.Single(detail.GetProperty("travelTimes").EnumerateArray(), t => t.GetProperty("campusId").GetGuid() == campusId);
        Assert.Equal((850, 12), (travel.GetProperty("straightLineMeters").GetInt32(), travel.GetProperty("walkMinutes").GetInt32()));
        Assert.False(detail.GetProperty("isSaved").GetBoolean());

        // Khách: tính theo mã thiết bị, một lần trong 24 giờ; không có mã thì không tính.
        await View(room, device: "device-1");
        await View(room, device: "device-1");
        await View(room);
        Assert.Equal(1, await Views(room));
        await Api.ExecuteAsync("update room_events set created_at = created_at - interval '25 hours' where room_id = @id", ("id", Guid.Parse(room)));
        await View(room, device: "device-1");
        Assert.Equal(2, await Views(room));

        // Người đăng nhập tính theo tài khoản; chủ trọ xem tin của mình không tính.
        await View(room, token: AccessOf(await CreateVerifiedAccount(NewEmail())));
        await View(room, token: landlord);
        Assert.Equal(3, await Views(room));

        // Tin đã cho thuê vẫn mở được; tin bị chủ trọ ẩn hoặc chưa duyệt thì không.
        await Sql("update rooms set status = 'Rented' where id = @id", room);
        Assert.Equal(HttpStatusCode.OK, (await Client.GetAsync($"/api/rooms/{room}")).StatusCode);
        await Sql("update rooms set status = 'Hidden' where id = @id", room);
        await AssertError(await Client.GetAsync($"/api/rooms/{room}"), HttpStatusCode.NotFound, "ROOM_NOT_FOUND");
        await AssertError(await Client.GetAsync($"/api/rooms/{await CreateRoom(landlord, propertyId)}"), HttpStatusCode.NotFound, "ROOM_NOT_FOUND");
    }

    // ---------- FR-SRCH-08, BR-25: Hiện số ----------

    [Fact]
    public async Task Only_signed_in_tenants_can_reveal_the_phone_and_each_click_is_logged()
    {
        var (_, landlord, propertyId) = await Setup();
        var room = await ApprovedRoom(landlord, propertyId);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Post($"/api/rooms/{room}/phone", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post($"/api/rooms/{room}/phone", null, accessToken: landlord)).StatusCode);

        var tenant = AccessOf(await CreateVerifiedAccount(NewEmail()));
        var phone = await Json(await Post($"/api/rooms/{room}/phone", null, accessToken: tenant));
        Assert.StartsWith("+84", phone.GetProperty("phone").GetString());
        await Post($"/api/rooms/{room}/phone", null, accessToken: tenant);
        Assert.Equal(2, await Api.ScalarAsync<long>("select count(*) from room_events where room_id = @id and event_type = 'PhoneReveal'",
            ("id", Guid.Parse(room))));
    }

    // ---------- FR-SRCH-09: ước tính chi phí ----------

    [Fact]
    public async Task Cost_estimate_follows_the_invoice_formula()
    {
        var (_, landlord, propertyId) = await Setup();
        var room = await ApprovedRoom(landlord, propertyId);

        // Dãy trọ thử: điện 3.500/kWh, nước 100.000/người, internet 100.000/phòng, rác 20.000/phòng, gửi xe 0.
        var estimate = await Json(await Client.GetAsync($"/api/rooms/{room}/cost-estimate?occupants=2"));
        Assert.Equal(3_170_000, estimate.GetProperty("total").GetInt64());
        Assert.Equal(1_585_000, estimate.GetProperty("perPerson").GetInt64());
        Assert.Equal(100, estimate.GetProperty("electricityKwh").GetInt32());
        Assert.False(estimate.GetProperty("waterAssumed").GetBoolean());

        await AssertError(await Client.GetAsync($"/api/rooms/{room}/cost-estimate?occupants=3"), HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        await Api.ExecuteAsync("update properties set water_billing_type = 'PerCubicMeter', water_price = 20000 where id = @id", ("id", Guid.Parse(propertyId)));
        var perM3 = await Json(await Client.GetAsync($"/api/rooms/{room}/cost-estimate?occupants=2&electricityKwh=50"));
        Assert.True(perM3.GetProperty("waterAssumed").GetBoolean());
        Assert.Equal(2_500_000 + 175_000 + 160_000 + 100_000 + 20_000, perM3.GetProperty("total").GetInt64());
        var given = await Json(await Client.GetAsync($"/api/rooms/{room}/cost-estimate?occupants=1&electricityKwh=0&waterM3=2.5"));
        Assert.Equal(2_500_000 + 50_000 + 100_000 + 20_000, given.GetProperty("total").GetInt64());
    }

    // ---------- FR-FAV-01, BR-37; FR-SRCH-10 ----------

    [Fact]
    public async Task Saved_rooms_keep_listings_that_stop_showing()
    {
        var (_, landlord, propertyId) = await Setup();
        var room = await ApprovedRoom(landlord, propertyId);
        var gone = await ApprovedRoom(landlord, propertyId);
        var email = NewEmail();
        var user = AccessOf(await CreateVerifiedAccount(email));

        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Put, $"/api/users/me/saved-rooms/{room}", null, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Put, $"/api/users/me/saved-rooms/{room}", null, user)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Put, $"/api/users/me/saved-rooms/{room}", null, user)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Put, $"/api/users/me/saved-rooms/{gone}", null, user)).StatusCode);
        await AssertError(await Send(HttpMethod.Put, $"/api/users/me/saved-rooms/{await CreateRoom(landlord, propertyId)}", null, user),
            HttpStatusCode.NotFound, "ROOM_NOT_FOUND");
        Assert.True((await Json(await Send(HttpMethod.Get, $"/api/rooms/{room}", null, user))).GetProperty("isSaved").GetBoolean());

        await Sql("update rooms set deleted_at = now() where id = @id", gone);
        var saved = await Json(await Send(HttpMethod.Get, "/api/users/me/saved-rooms", null, user));
        Assert.Equal(2, saved.GetArrayLength());
        // Đồng hồ giả của test đứng yên nên hai tin lưu cùng thời điểm: so theo id, không theo thứ tự.
        var available = saved.EnumerateArray().ToDictionary(
            s => s.GetProperty("room").GetProperty("id").GetString()!, s => s.GetProperty("isAvailable").GetBoolean());
        Assert.False(available[gone]);
        Assert.True(available[room]);

        Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Delete, $"/api/users/me/saved-rooms/{room}", null, user)).StatusCode);
        Assert.Equal(1, (await Json(await Send(HttpMethod.Get, "/api/users/me/saved-rooms", null, user))).GetArrayLength());

        // Tối đa 200 tin.
        var userId = await Api.ScalarAsync<Guid>("select id from users where email = @e", ("e", email));
        await Api.ExecuteAsync("""
            with copies as (
                insert into rooms (property_id, title, room_type, area_m2, max_occupants, gender_restriction, monthly_rent, deposit,
                                   description, images, status, approval_status)
                select property_id, title, room_type, area_m2, max_occupants, gender_restriction, monthly_rent, deposit,
                       description, images, 'Available', 'Approved'
                from rooms, generate_series(1, 199) where id = @keep
                returning id)
            insert into favorites (user_id, room_id) select @u, id from copies
            """, ("u", userId), ("keep", Guid.Parse(room)));
        await AssertError(await Send(HttpMethod.Put, $"/api/users/me/saved-rooms/{room}", null, user), HttpStatusCode.Conflict, "SAVED_LIMIT_REACHED");
    }

    [Fact]
    public async Task Viewed_history_lists_each_room_once_newest_first()
    {
        var (_, landlord, propertyId) = await Setup();
        var first = await ApprovedRoom(landlord, propertyId);
        var second = await ApprovedRoom(landlord, propertyId);
        var user = AccessOf(await CreateVerifiedAccount(NewEmail()));

        Assert.Equal(HttpStatusCode.Unauthorized, (await Client.GetAsync("/api/users/me/viewed-rooms")).StatusCode);
        await View(first, token: user);
        await View(second, token: user);
        // Lượt xem cũ hơn 24 giờ: xem lại thì ghi lượt mới, phòng lên đầu lịch sử.
        await Api.ExecuteAsync("update room_events set created_at = created_at - interval '25 hours' where room_id = @id", ("id", Guid.Parse(first)));
        await View(first, token: user);

        var viewed = await Json(await Send(HttpMethod.Get, "/api/users/me/viewed-rooms", null, user));
        Assert.Equal([first, second], viewed.EnumerateArray().Select(v => v.GetProperty("room").GetProperty("id").GetString()!).ToArray());
    }

    // ---------- Helpers ----------

    private async Task<(string Province, string Landlord, string PropertyId)> Setup()
    {
        var (wardId, province) = await CreateWard();
        var landlord = await Landlord();
        return (province, landlord, await CreateProperty(landlord, wardId));
    }

    private async Task<string> ApprovedRoom(string landlord, string propertyId, long rent = 2_500_000)
    {
        var res = await Post($"{LandlordProperties}/{propertyId}/rooms", RoomBody(rent: rent, deposit: rent), accessToken: landlord);
        Assert.True(res.StatusCode == HttpStatusCode.Created, await res.Content.ReadAsStringAsync());
        var id = (await Json(res)).GetProperty("id").GetString()!;
        await Approve(id);
        return id;
    }

    private Task Sql(string sql, string roomId) => Api.ExecuteAsync(sql, ("id", Guid.Parse(roomId)));

    private async Task<string[]> Ids(string query, bool sorted = true)
    {
        var res = await Client.GetAsync($"/api/rooms?{query}");
        var body = await Json(res);
        Assert.True(res.StatusCode == HttpStatusCode.OK, body.ToString());
        var ids = body.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetString()!);
        return sorted ? ids.Order().ToArray() : ids.ToArray();
    }

    private async Task View(string roomId, string? device = null, string? token = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"/api/rooms/{roomId}");
        if (device is not null) request.Headers.Add("X-Device-Id", device);
        if (token is not null) request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(request)).StatusCode);
    }

    private Task<long> Views(string roomId) =>
        Api.ScalarAsync<long>("select count(*) from room_events where room_id = @id and event_type = 'View'", ("id", Guid.Parse(roomId)));
}
