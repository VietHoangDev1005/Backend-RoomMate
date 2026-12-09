using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.Exceptions;
using RoomMate.Domain.Settings;
using RoomMate.Tests.Infrastructure;

namespace RoomMate.Tests;

/// <summary>FR-AI-01 đến 04, BR-70 đến BR-75. Gemini là bản giả (FakeGeminiClient), không gọi API thật.</summary>
public sealed class AiTests(ApiFactory api) : ApiTestBase(api)
{
    private FakeGeminiClient Gemini => Api.Gemini;

    // ---------------- FR-AI-01 ----------------

    [Fact]
    public async Task Search_turns_a_sentence_into_clean_filters_matches_the_campus_and_caches_the_result()
    {
        Gemini.Reset();
        var (wardId, province) = await CreateWard();
        var school = $"Đại học Kiểm Thử Zq{Random.Shared.Next(100_000, 999_999)}";
        var campusId = await Campus(school, "Cơ sở chính", wardId);
        var ac = await Api.ScalarAsync<int>("select id from amenities where code = 'air_conditioner'");
        var (token, userId) = await User();
        var query = $"Phòng trọ dưới 3 triệu gần {school[8..]} có máy lạnh, giờ giấc tự do";

        Gemini.Responder = _ => FakeGeminiClient.Reply(new
        {
            maxRent = 3_000_000, minRent = (long?)null, schoolName = school[8..], amenityCodes = new[] { "air_conditioner", "jacuzzi" },
            noCurfew = true, roomTypes = new[] { "BoardingRoom", "Castle" }, provinceName = "Tỉnh Thử " + province, occupants = 99, sort = (string?)null,
        });

        var result = await Json(await Search(query, token));
        Assert.Equal("Ai", result.GetProperty("source").GetString());
        var f = result.GetProperty("filters");
        Assert.Equal(3_000_000, f.GetProperty("maxRent").GetInt64());
        Assert.Equal([ac], f.GetProperty("amenityIds").EnumerateArray().Select(x => x.GetInt32()));      // mã lạ bị bỏ
        Assert.Equal(["BoardingRoom"], f.GetProperty("roomTypes").EnumerateArray().Select(x => x.GetString()));
        Assert.True(f.GetProperty("noCurfew").GetBoolean());
        Assert.Equal(JsonValueKind.Null, f.GetProperty("occupants").ValueKind);                           // 99 người: ngoài khoảng, bỏ
        Assert.Equal(province, f.GetProperty("provinceCode").GetString());
        Assert.Equal(campusId, f.GetProperty("campusId").GetGuid());
        Assert.Equal(3, f.GetProperty("radiusKm").GetInt32());
        Assert.Equal("nearest", f.GetProperty("sort").GetString());
        Assert.Single(result.GetProperty("campusOptions").EnumerateArray());
        Assert.Equal(19, result.GetProperty("remainingToday").GetInt32());

        // Gemini chỉ nhận câu tìm kiếm (BR-72) và danh sách mã tiện ích.
        var sent = Assert.Single(Gemini.Requests);
        Assert.Equal(query, sent.UserText);
        Assert.Contains("air_conditioner", sent.SystemInstruction);
        Assert.Null(sent.ImageUrl);

        // Bộ lọc dùng được ngay với GET /api/rooms.
        Assert.Equal(HttpStatusCode.OK, (await Client.GetAsync(
            $"/api/rooms?maxRent=3000000&amenityIds={ac}&roomTypes=BoardingRoom&noCurfew=true&provinceCode={province}&campusId={campusId}&radiusKm=3&sort=nearest")).StatusCode);

        // FR-AI-04: log đủ thông tin, trừ 1 lượt, lưu hash và kết quả để dùng lại.
        Assert.Equal("fake-gemini|120|30|50|t|t|64", await Api.ScalarAsync<string>("""
            select concat_ws('|', model, input_tokens, output_tokens, latency_ms, success, counted_toward_quota, length(query_hash))
            from external_logs where user_id = @u and feature = 'NlSearch'
            """, ("u", userId)));

        // BR-74: cùng câu (khác hoa thường, khoảng trắng) dùng lại kết quả, không gọi Gemini, không trừ lượt.
        var again = await Json(await Search("  " + query.ToUpperInvariant().Replace(" ", "   ") + " ", token));
        Assert.Equal("Cache", again.GetProperty("source").GetString());
        Assert.Equal(campusId, again.GetProperty("filters").GetProperty("campusId").GetGuid());
        Assert.Equal(19, again.GetProperty("remainingToday").GetInt32());
        Assert.Single(Gemini.Requests);
        Assert.Equal(1L, await Api.ScalarAsync<long>(
            "select count(*) from external_logs where user_id = @u and provider = 'Gemini' and counted_toward_quota", ("u", userId)));

        // Người khác gõ cùng câu cũng dùng lại được.
        Assert.Equal("Cache", (await Json(await Search(query, (await User()).Token))).GetProperty("source").GetString());
    }

    [Fact]
    public async Task Search_asks_the_user_to_choose_when_several_campuses_match()
    {
        Gemini.Reset();
        var wardId = (await CreateWard()).WardId;
        var school = $"Bách Khoa Thử Xy{Random.Shared.Next(100_000, 999_999)}";
        var hanoi = await Campus($"Đại học {school} Hà Nội", "Cơ sở 1", wardId);
        var hcm = await Campus($"Đại học {school} TP.HCM", "Cơ sở Lý Thường Kiệt", wardId);
        await Campus("Đại học Kinh Tế Khác Hẳn", "Cơ sở A", wardId);
        Gemini.Responder = _ => FakeGeminiClient.Reply(new { schoolName = school, maxMinutes = 12, travelMode = "walk" });

        var result = await Json(await Search($"phòng gần {school} đi bộ 12 phút " + Guid.NewGuid().ToString("N")[..6], (await User()).Token));
        Assert.Equal(new[] { hanoi, hcm }.Order(), result.GetProperty("campusOptions").EnumerateArray().Select(c => c.GetProperty("id").GetGuid()).Order());
        Assert.Equal(school, result.GetProperty("schoolName").GetString());
        var f = result.GetProperty("filters");
        // Chưa chọn cơ sở thì chưa lọc theo trường (bộ lọc vẫn hợp lệ).
        foreach (var field in new[] { "campusId", "radiusKm", "maxMinutes", "travelMode", "sort" })
            Assert.Equal(JsonValueKind.Null, f.GetProperty(field).ValueKind);

        // Khớp một cơ sở với thời gian đi: làm tròn lên mốc 15 phút, giữ cách đi.
        var single = await Campus($"Học viện {school} Độc Nhất", "Cơ sở 1", wardId);
        Gemini.Responder = _ => FakeGeminiClient.Reply(new { schoolName = $"Học viện {school} Độc Nhất", maxMinutes = 12, travelMode = "walk" });
        var one = (await Json(await Search("gần học viện độc nhất " + Guid.NewGuid().ToString("N")[..6], (await User()).Token))).GetProperty("filters");
        Assert.Equal(single, one.GetProperty("campusId").GetGuid());
        Assert.Equal((15, "walk"), (one.GetProperty("maxMinutes").GetInt32(), one.GetProperty("travelMode").GetString()));
        Assert.Equal(JsonValueKind.Null, one.GetProperty("radiusKm").ValueKind);
    }

    [Fact]
    public async Task Search_falls_back_to_keyword_search_without_using_a_request_when_ai_fails()
    {
        Gemini.Reset();
        var (token, userId) = await User();

        // Gemini lỗi hoặc quá 10 giây (BR-73).
        Gemini.Responder = _ => throw new AppException(503, "AI_TIMEOUT", "slow");
        var timeout = await Json(await Search("phòng có gác lửng quận 3", token));
        Assert.Equal("Keyword", timeout.GetProperty("source").GetString());
        Assert.Equal("phòng có gác lửng quận 3", timeout.GetProperty("filters").GetProperty("q").GetString());
        Assert.Equal(20, timeout.GetProperty("remainingToday").GetInt32());

        // Gemini trả JSON hỏng.
        Gemini.Responder = _ => new GeminiReply("not json", "fake-gemini", 10, 2, 40);
        Assert.Equal("Keyword", (await Json(await Search("phòng có ban công", token))).GetProperty("source").GetString());

        // Chưa cấu hình key: không gọi, không ghi log.
        Gemini.IsConfigured = false;
        Assert.Equal("Keyword", (await Json(await Search("phòng có thang máy", token))).GetProperty("source").GetString());

        Assert.Equal("AI_OUTPUT_INVALID,AI_TIMEOUT", await Api.ScalarAsync<string>(
            "select string_agg(error_code, ',' order by error_code) from external_logs where user_id = @u and not success and not counted_toward_quota",
            ("u", userId)));
        Assert.Equal(2, Gemini.Requests.Count);

        // Lỗi không lưu vào cache: lần sau vẫn gọi Gemini.
        Gemini.Reset();
        Gemini.Responder = _ => FakeGeminiClient.Reply(new { keyword = "gác lửng" });
        Assert.Equal("Ai", (await Json(await Search("phòng có gác lửng quận 3", token))).GetProperty("source").GetString());
    }

    [Fact]
    public async Task Search_limits_signed_in_users_and_guests_per_day()
    {
        Gemini.Reset();
        Gemini.Responder = _ => FakeGeminiClient.Reply(new { maxRent = 2_000_000 });
        await AssertError(await Search("phòng rẻ", null), HttpStatusCode.BadRequest, "DEVICE_ID_REQUIRED");
        await AssertError(await Search("", (await User()).Token), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        await AssertError(await Search(new string('a', 301), (await User()).Token), HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        // Khách: 5 lượt mỗi thiết bị.
        var device = "device-" + Guid.NewGuid().ToString("N");
        var ip = NewIp();
        for (var i = 0; i < 5; i++)
            Assert.Equal(4 - i, (await Json(await Search($"phòng rẻ {device} {i}", null, device, ip))).GetProperty("remainingToday").GetInt32());
        var limited = await AssertError(await Search($"phòng rẻ {device} 5", null, device, ip), HttpStatusCode.TooManyRequests, "AI_QUOTA_EXCEEDED");
        Assert.InRange(limited.GetProperty("retryAfterSeconds").GetInt32(), 1, 86_400);
        // Câu đã có trong cache vẫn dùng được khi hết lượt (BR-74 không trừ lượt).
        Assert.Equal("Cache", (await Json(await Search($"phòng rẻ {device} 0", null, device, ip))).GetProperty("source").GetString());

        // Khách: tối đa 20 lượt mỗi IP, dù đổi mã thiết bị.
        var busyIp = NewIp();
        await Seed("NlSearch", 20, ip: busyIp, device: "other-device");
        await AssertError(await Search("phòng rẻ ip " + Guid.NewGuid(), null, "fresh-" + Guid.NewGuid().ToString("N"), busyIp),
            HttpStatusCode.TooManyRequests, "AI_QUOTA_EXCEEDED");

        // Người đã đăng nhập: 20 lượt mỗi ngày; lượt của hôm qua (giờ Việt Nam) không tính.
        var (token, userId) = await User();
        await Seed("NlSearch", 20, userId, at: Yesterday());
        await Seed("NlSearch", 19, userId);
        Assert.Equal(0, (await Json(await Search("phòng rẻ user " + Guid.NewGuid(), token))).GetProperty("remainingToday").GetInt32());
        await AssertError(await Search("phòng rẻ user " + Guid.NewGuid(), token), HttpStatusCode.TooManyRequests, "AI_QUOTA_EXCEEDED");
    }

    [Fact]
    public async Task Ai_uses_the_regular_flow_when_the_free_tier_daily_limit_is_reached()
    {
        Gemini.Reset();
        Gemini.Responder = _ => FakeGeminiClient.Reply(new { maxRent = 2_000_000 });
        var limit = Api.Services.GetRequiredService<IOptions<GeminiSettings>>().Value.ProviderDailyRequestLimit;
        var used = await Api.ScalarAsync<long>("""
            select count(*) from external_logs where provider = 'Gemini' and created_at >= @since and (counted_toward_quota or not success)
            """, ("since", StartOfVietnamDay()));
        await Api.ExecuteAsync("""
            insert into external_logs (provider, feature, success, error_code, counted_toward_quota, created_at)
            select 'Gemini', 'MeterOcr', false, 'TEST_CAP', false, @at from generate_series(1, @n)
            """, ("at", Api.Time.GetUtcNow().UtcDateTime), ("n", (int)Math.Max(0, limit - used)));
        try
        {
            var result = await Json(await Search("phòng giá rẻ cap " + Guid.NewGuid(), (await User()).Token));
            Assert.Equal("Keyword", result.GetProperty("source").GetString());
            Assert.Empty(Gemini.Requests);
        }
        finally
        {
            await Api.ExecuteAsync("delete from external_logs where error_code = 'TEST_CAP'");
        }
    }

    // ---------------- FR-AI-02 ----------------

    [Fact]
    public async Task Meter_reading_prefills_a_number_only_when_the_photo_is_clear()
    {
        Gemini.Reset();
        var (token, userId) = await User();
        var url = MeterPhoto();
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post("/api/ai/meter-reading", new { imageUrl = url, meterType = "Electricity" })).StatusCode);
        var invalid = await AssertError(await Post("/api/ai/meter-reading", new { imageUrl = "https://evil.example.com/a.jpg", meterType = "Gas" }, accessToken: token),
            HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        Assert.True(invalid.GetProperty("errors").TryGetProperty("imageUrl", out _));
        Assert.True(invalid.GetProperty("errors").TryGetProperty("meterType", out _));
        Assert.Empty(Gemini.Requests);

        Gemini.Responder = _ => FakeGeminiClient.Reply(new { readable = true, reading = 1234, confidence = 0.934 });
        var read = await Json(await Post("/api/ai/meter-reading", new { imageUrl = url, meterType = "electricity" }, accessToken: token));
        Assert.Equal((1234, 0.93, 29), (read.GetProperty("reading").GetInt32(), read.GetProperty("confidence").GetDouble(),
            read.GetProperty("remainingToday").GetInt32()));
        // Ảnh gửi đi là bản Cloudinary đã biến đổi (không còn EXIF - BR-72), cùng ảnh gốc.
        var sent = Assert.Single(Gemini.Requests);
        Assert.Equal(url.Replace("/image/upload/", "/image/upload/c_limit,w_1600,h_1600/"), sent.ImageUrl);
        Assert.Contains("electricity", sent.SystemInstruction);

        // Không chắc chắn hoặc không đọc được: để trống ô số (BR-71) nhưng vẫn trừ lượt (Gemini đã trả lời).
        Gemini.Responder = _ => FakeGeminiClient.Reply(new { readable = true, reading = 88, confidence = 0.4 });
        var unsure = await Json(await Post("/api/ai/meter-reading", new { imageUrl = url, meterType = "Water" }, accessToken: token));
        Assert.Equal(JsonValueKind.Null, unsure.GetProperty("reading").ValueKind);
        Assert.False(string.IsNullOrEmpty(unsure.GetProperty("message").GetString()));
        Gemini.Responder = _ => FakeGeminiClient.Reply(new { readable = false, reading = (int?)null, confidence = 0.0 });
        Assert.Equal(JsonValueKind.Null, (await Json(await Post("/api/ai/meter-reading", new { imageUrl = url, meterType = "Water" }, accessToken: token)))
            .GetProperty("reading").ValueKind);

        // Gemini lỗi: nhập tay, không trừ lượt (BR-73).
        Gemini.Responder = _ => throw new AppException(503, "AI_IMAGE_UNAVAILABLE", "x");
        var failed = await Json(await Post("/api/ai/meter-reading", new { imageUrl = url, meterType = "Water" }, accessToken: token));
        Assert.Equal((JsonValueKind.Null, 27), (failed.GetProperty("reading").ValueKind, failed.GetProperty("remainingToday").GetInt32()));
        Assert.Equal(3L, await Api.ScalarAsync<long>(
            "select count(*) from external_logs where user_id = @u and feature = 'MeterOcr' and counted_toward_quota", ("u", userId)));

        // 30 lượt mỗi ngày.
        await Seed("MeterOcr", 27, userId);
        await AssertError(await Post("/api/ai/meter-reading", new { imageUrl = url, meterType = "Water" }, accessToken: token),
            HttpStatusCode.TooManyRequests, "AI_QUOTA_EXCEEDED");
    }

    // ---------------- FR-AI-03 ----------------

    [Fact]
    public async Task Listing_description_uses_only_room_facts_and_rejects_bad_drafts()
    {
        Gemini.Reset();
        var landlord = await Landlord();
        var (wardId, _) = await CreateWard();
        var propertyId = await CreateProperty(landlord, wardId);
        var campusId = await Campus("Đại học Mô Tả Thử", "Cơ sở Gần", wardId);
        // Chỉ giữ đúng một trường gần (bỏ khoảng cách tới cơ sở trường của test khác đã tính lúc tạo dãy).
        await Api.ExecuteAsync("delete from property_campus_travel where property_id = @p; insert into property_campus_travel (property_id, campus_id, straight_line_meters, road_distance_meters, motorbike_seconds) values (@p, @c, 100, 1200, 240)",
            ("p", Guid.Parse(propertyId)), ("c", campusId));
        var ac = await Api.ScalarAsync<int>("select id from amenities where code = 'air_conditioner'");
        var body = new { propertyId, roomType = "BoardingRoom", areaM2 = 20.5, maxOccupants = 2, genderRestriction = "Female", amenityIds = new[] { ac } };
        var text = string.Join(' ', Enumerable.Repeat("A bright and quiet room for students near campus.", 20)); // 160 từ
        Gemini.Responder = _ => FakeGeminiClient.Reply(new { description = text });

        var result = await Json(await Post("/api/ai/listing-description", body, accessToken: landlord));
        Assert.Equal((text, 9), (result.GetProperty("description").GetString(), result.GetProperty("remainingToday").GetInt32()));

        // BR-72, BR-75: chỉ gửi thông số phòng và khu vực; không gửi tên dãy, số nhà, thông tin chủ trọ.
        var sent = Assert.Single(Gemini.Requests);
        var personal = await Api.ScalarAsync<string>("""
            select concat_ws('|', p.name, p.address_line, u.full_name, u.email, u.phone)
            from properties p join users u on u.id = p.landlord_id where p.id = @p
            """, ("p", Guid.Parse(propertyId)));
        foreach (var value in personal!.Split('|'))
            Assert.DoesNotContain(value, sent.UserText + sent.SystemInstruction);
        foreach (var fact in new[] { "Phường Thử", "Air conditioner", "Female", "23:00", "Đại học Mô Tả Thử", "1.2", "\"motorbikeMinutes\":4" })
            Assert.True(sent.UserText.Contains(fact), fact + " missing in " + sent.UserText.Replace('\n', ' '));
        // Không gửi giá: mô tả lưu cứng trong tin sẽ sai khi chủ trọ đổi giá thuê hay giá điện nước của dãy.
        var fees = await Api.ScalarAsync<string>("""
            select concat_ws('|', electricity_price, water_price, internet_fee, parking_fee) from properties where id = @p
            """, ("p", Guid.Parse(propertyId)));
        foreach (var fact in new[] { "Vnd", "Price", "Fee", "rent", "deposit" }.Concat(fees!.Split('|').Where(f => f.Length >= 4)))
            Assert.False(sent.UserText.Contains(fact, StringComparison.OrdinalIgnoreCase), fact + " sent in " + sent.UserText.Replace('\n', ' '));
        Assert.Contains("Never mention rent", sent.SystemInstruction);
        Assert.Equal(0.9, sent.Temperature);

        // Bản nháp quá ngắn, có số điện thoại/link hay có số tiền: báo tạm thời không khả dụng, không trừ lượt.
        Gemini.Responder = _ => FakeGeminiClient.Reply(new { description = "Nice room." });
        await AssertError(await Post("/api/ai/listing-description", body, accessToken: landlord), HttpStatusCode.ServiceUnavailable, "AI_UNAVAILABLE");
        Gemini.Responder = _ => FakeGeminiClient.Reply(new { description = text + " Call 0912 345 678." });
        await AssertError(await Post("/api/ai/listing-description", body, accessToken: landlord), HttpStatusCode.ServiceUnavailable, "AI_UNAVAILABLE");
        foreach (var money in new[] { " Rent is 2,500,000 VND a month.", " Electricity costs 3.500 per kWh.", " Only 3 triệu per month.", " Parking is 100k." })
        {
            Gemini.Responder = _ => FakeGeminiClient.Reply(new { description = text + money });
            await AssertError(await Post("/api/ai/listing-description", body, accessToken: landlord), HttpStatusCode.ServiceUnavailable, "AI_UNAVAILABLE");
        }
        Gemini.Responder = _ => throw new AppException(503, "AI_QUOTA_EXHAUSTED", "x");
        await AssertError(await Post("/api/ai/listing-description", body, accessToken: landlord), HttpStatusCode.ServiceUnavailable, "AI_UNAVAILABLE");
        Assert.Equal(1L, await Api.ScalarAsync<long>("""
            select count(*) from external_logs l join properties p on p.landlord_id = l.user_id
            where p.id = @p and l.feature = 'ListingDescription' and l.counted_toward_quota
            """, ("p", Guid.Parse(propertyId))));

        // Quyền và dữ liệu vào.
        Assert.Equal(HttpStatusCode.Forbidden, (await Post("/api/ai/listing-description", body, accessToken: (await User()).Token)).StatusCode);
        await AssertError(await Post("/api/ai/listing-description", body, accessToken: await Landlord()), HttpStatusCode.NotFound, "PROPERTY_NOT_FOUND");
        await AssertError(await Post("/api/ai/listing-description", new { propertyId, roomType = "Castle", areaM2 = 0 }, accessToken: landlord),
            HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        // 10 lượt mỗi ngày.
        var landlordId = await Api.ScalarAsync<Guid>("select landlord_id from properties where id = @p", ("p", Guid.Parse(propertyId)));
        await Seed("ListingDescription", 9, landlordId);
        Gemini.Responder = _ => FakeGeminiClient.Reply(new { description = text });
        await AssertError(await Post("/api/ai/listing-description", body, accessToken: landlord), HttpStatusCode.TooManyRequests, "AI_QUOTA_EXCEEDED");
    }

    // ---------------- Helpers ----------------

    private async Task<HttpResponseMessage> Search(string query, string? token, string? device = null, string? ip = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/ai/search") { Content = JsonContent.Create(new { query }) };
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (device is not null) request.Headers.Add("X-Device-Id", device);
        request.Headers.Add("X-Test-Client-IP", ip ?? NewIp());
        return await Client.SendAsync(request);
    }

    private async Task<(string Token, Guid Id)> User()
    {
        var session = await CreateVerifiedAccount(NewEmail());
        return (AccessOf(session), Guid.Parse(session.GetProperty("user").GetProperty("id").GetString()!));
    }

    private async Task<Guid> Campus(string school, string name, int wardId)
    {
        var id = Guid.NewGuid();
        await Api.ExecuteAsync("""
            insert into campuses (id, school_name, name, address, ward_id, location)
            values (@id, @s, @n, '1 Đường Thử', @w, ST_GeogFromText('POINT(106.66 10.77)'))
            """, ("id", id), ("s", school), ("n", name), ("w", wardId));
        return id;
    }

    private string MeterPhoto()
    {
        var cloud = Api.Services.GetRequiredService<IOptions<CloudinarySettings>>().Value.CloudName;
        return $"https://res.cloudinary.com/{(string.IsNullOrWhiteSpace(cloud) ? "demo" : cloud)}/image/upload/v1700000000/roommate/meter-{Guid.NewGuid():N}.jpg";
    }

    private Task Seed(string feature, int count, Guid? userId = null, string? ip = null, string? device = null, DateTime? at = null) => Api.ExecuteAsync("""
        insert into external_logs (provider, feature, user_id, device_id, ip_address, model, success, counted_toward_quota, created_at)
        select 'Gemini', @f, @u, @d, @ip, 'seed', true, true, @at from generate_series(1, @n)
        """, ("f", feature), ("u", userId), ("d", device), ("ip", ip), ("at", at ?? Api.Time.GetUtcNow().UtcDateTime), ("n", count));

    private DateTime StartOfVietnamDay() => Api.Time.GetUtcNow().UtcDateTime.AddHours(7).Date.AddHours(-7);

    private DateTime Yesterday() => StartOfVietnamDay().AddMinutes(-1);
}
