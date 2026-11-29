using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RoomMate.Application.Services;
using RoomMate.Presentation.BackgroundServices;
using RoomMate.Tests.Infrastructure;

namespace RoomMate.Tests;

/// <summary>FR-SRCH-03, FR-SRCH-06, BR-21, BR-22, BR-23, BR-24, NFR-12.</summary>
public sealed class CampusDistanceTests(ApiFactory api) : ApiTestBase(api)
{
    // Cơ sở trường thử; dãy trọ đặt lệch về phía bắc: 0,007° ≈ 780 m, 0,022° ≈ 2,4 km, 0,11° ≈ 12 km.
    private const double CampusLat = 10.7726, CampusLon = 106.6576;

    [Fact]
    public async Task Straight_line_distances_are_stored_for_campuses_within_10_km()
    {
        var s = await Setup();

        var near = await TravelRow(s.Near, s.CampusId);
        Assert.InRange(near!.Value, 740, 820);
        Assert.InRange((await TravelRow(s.Mid, s.CampusId))!.Value, 2350, 2550);
        Assert.Null(await TravelRow(s.Far, s.CampusId));

        // Dời dãy trọ: tính lại ngay; dãy trọ chờ tính thời gian đi.
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Put, $"{LandlordProperties}/{s.Far}",
            PropertyBody(s.WardId, latitude: CampusLat + 0.03), s.Landlord)).StatusCode);
        Assert.InRange((await TravelRow(s.Far, s.CampusId))!.Value, 3200, 3500);
        Assert.Null(await Api.ScalarAsync<DateTime?>("select travel_times_computed_at from properties where id = @id", ("id", Guid.Parse(s.Far))));

        // Dời cơ sở trường (BR-23): dòng cũ bị xóa, dãy trọ quanh vị trí mới được tính lại.
        await Api.ExecuteAsync("update properties set travel_times_computed_at = now() where id = @id", ("id", Guid.Parse(s.Near)));
        var moved = await Send(HttpMethod.Put, $"/api/admin/campuses/{s.CampusId}", CampusBody(s.WardId, CampusLat + 0.007), s.Admin);
        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        Assert.InRange((await TravelRow(s.Near, s.CampusId))!.Value, 0, 5);
        Assert.Null(await Api.ScalarAsync<DateTime?>("select travel_times_computed_at from properties where id = @id", ("id", Guid.Parse(s.Near))));
    }

    [Fact]
    public async Task Radius_filter_and_nearest_sort_use_the_selected_campus()
    {
        var s = await Setup();
        var p = $"provinceCode={s.Province}&campusId={s.CampusId}";

        Assert.Equal([s.NearRoom], await Ids($"{p}&radiusKm=1"));
        Assert.Equal(new[] { s.NearRoom, s.MidRoom }.Order(), await Ids($"{p}&radiusKm=3"));
        // Trường đã chọn mà không có bán kính: chỉ các dãy trong 10 km.
        Assert.Equal(new[] { s.NearRoom, s.MidRoom }.Order(), await Ids(p));
        Assert.Equal([s.NearRoom, s.MidRoom], await Ids($"{p}&sort=nearest", sorted: false));

        var card = (await Json(await Client.GetAsync($"/api/rooms?{p}&radiusKm=1"))).GetProperty("items")[0].GetProperty("campus");
        Assert.InRange(card.GetProperty("straightLineMeters").GetInt32(), 740, 820);
        Assert.Equal(JsonValueKind.Null, card.GetProperty("walkMinutes").ValueKind);

        foreach (var query in new[] { "sort=nearest", "radiusKm=3", $"campusId={s.CampusId}&radiusKm=4",
                     $"campusId={s.CampusId}&maxMinutes=15", $"campusId={s.CampusId}&maxMinutes=12&travelMode=walk",
                     $"campusId={s.CampusId}&radiusKm=1&maxMinutes=10&travelMode=walk", $"campusId={Guid.NewGuid()}" })
            await AssertError(await Client.GetAsync($"/api/rooms?{query}"), HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        await Send(HttpMethod.Patch, $"/api/admin/campuses/{s.CampusId}/visibility", new { isHidden = true }, s.Admin);
        await AssertError(await Client.GetAsync($"/api/rooms?{p}"), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    [Fact]
    public async Task Travel_time_filter_skips_properties_without_times_until_the_job_computes_them()
    {
        var s = await Setup();
        var p = $"provinceCode={s.Province}&campusId={s.CampusId}";
        Assert.Empty(await Ids($"{p}&maxMinutes=30&travelMode=motorbike"));

        await OnlyThesePending(s.Near, s.Mid, s.Far);
        TravelTimeService.ResetPause();
        var logsBefore = await OrsLogs();
        Api.Travel.IsConfigured = true;
        try
        {
            // Dãy xa (~12 km) không có cơ sở nào trong 10 km nên không tốn request; hai dãy còn lại mỗi dãy 3 request.
            var result = await RunJob();
            Assert.Equal((3, 6, false), (result.PropertiesTimed, result.Requests, result.PausedUntilTomorrow));
        }
        finally
        {
            Api.Travel.IsConfigured = false;
        }

        // Đi bộ 1,25 m/s: dãy gần (~780 m) mất ~10,4 phút; xe máy 8 m/s: dãy ~2,4 km mất ~5 phút.
        Assert.Empty(await Ids($"{p}&maxMinutes=10&travelMode=walk"));
        Assert.Equal([s.NearRoom], await Ids($"{p}&maxMinutes=15&travelMode=walk"));
        Assert.Equal(new[] { s.NearRoom, s.MidRoom }.Order(), await Ids($"{p}&maxMinutes=10&travelMode=motorbike"));
        Assert.Equal([s.NearRoom], await Ids($"{p}&maxMinutes=10&travelMode=bike"));

        var detail = await Json(await Client.GetAsync($"/api/rooms/{s.NearRoom}"));
        var travel = detail.GetProperty("travelTimes").EnumerateArray().Single(t => t.GetProperty("campusId").GetString() == s.CampusId);
        Assert.Equal(11, travel.GetProperty("walkMinutes").GetInt32());
        Assert.NotNull(await Api.ScalarAsync<DateTime?>("select travel_times_computed_at from properties where id = @id", ("id", Guid.Parse(s.Near))));
        Assert.Equal(6, await OrsLogs() - logsBefore);
    }

    [Fact]
    public async Task Failures_and_the_daily_quota_pause_the_job_until_tomorrow()
    {
        var s = await Setup();
        await OnlyThesePending(s.Near);
        TravelTimeService.ResetPause();
        Api.Travel.IsConfigured = true;
        try
        {
            Api.Travel.Fail = true;
            var failed = await RunJob();
            Assert.True(failed.PausedUntilTomorrow);
            Assert.Null(await Api.ScalarAsync<DateTime?>("select travel_times_computed_at from properties where id = @id", ("id", Guid.Parse(s.Near))));
            Assert.True(await Api.ScalarAsync<long>("select count(*) from external_logs where provider = 'OpenRouteService' and not success") >= 1);

            // Đang tạm dừng: không gọi ORS nữa dù dịch vụ đã ổn.
            Api.Travel.Fail = false;
            var calls = Api.Travel.Calls;
            Assert.True((await RunJob()).PausedUntilTomorrow);
            Assert.Equal(calls, Api.Travel.Calls);

            // Hết hạn mức ngày (500 request): dừng trước khi gọi.
            TravelTimeService.ResetPause();
            var today = Api.Time.GetUtcNow().UtcDateTime;
            var used = await Api.ScalarAsync<long>("select count(*) from external_logs where provider = 'OpenRouteService' and created_at >= @t",
                ("t", today.AddHours(7).Date.AddHours(-7)));
            await Api.ExecuteAsync("""
                insert into external_logs (provider, success, counted_toward_quota, created_at)
                select 'OpenRouteService', true, true, @t from generate_series(1, @n)
                """, ("t", today), ("n", (int)(498 - used)));
            Assert.True((await RunJob()).PausedUntilTomorrow);
            Assert.Equal(calls, Api.Travel.Calls);
        }
        finally
        {
            Api.Travel.IsConfigured = false;
            Api.Travel.Fail = false;
            TravelTimeService.ResetPause();
            await Api.ExecuteAsync("delete from external_logs where provider = 'OpenRouteService'");
        }
    }

    [Fact]
    public async Task Map_returns_one_pin_per_property_inside_the_area()
    {
        var s = await Setup();
        await ApprovedRoom(s.Landlord, s.Near, rent: 1_800_000);
        var area = $"north={CampusLat + 0.01}&south={CampusLat}&east={CampusLon + 0.01}&west={CampusLon - 0.01}";

        var pins = await Json(await Client.GetAsync($"/api/rooms/map?provinceCode={s.Province}&{area}"));
        var pin = Assert.Single(pins.EnumerateArray());
        Assert.Equal(s.Near, pin.GetProperty("propertyId").GetString());
        Assert.Equal((1_800_000, 2), (pin.GetProperty("minRent").GetInt64(), pin.GetProperty("roomCount").GetInt32()));

        Assert.Equal(3, (await Json(await Client.GetAsync($"/api/rooms/map?provinceCode={s.Province}"))).GetArrayLength());
        // "Tìm trong khu vực này" cũng lọc danh sách.
        Assert.Equal(2, (await Json(await Client.GetAsync($"/api/rooms?provinceCode={s.Province}&{area}"))).GetProperty("totalCount").GetInt32());
        await AssertError(await Client.GetAsync($"/api/rooms/map?north=10&south=11&east=107&west=106"), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        await AssertError(await Client.GetAsync($"/api/rooms/map?north=11"), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    // ---------- Helpers ----------

    private sealed record Scene(
        string Admin, string Landlord, int WardId, string Province, string CampusId,
        string Near, string Mid, string Far, string NearRoom, string MidRoom, string FarRoom);

    /// <summary>Một cơ sở trường và ba dãy trọ (~780 m, ~2,4 km, ~12 km), mỗi dãy một phòng đã duyệt.</summary>
    private async Task<Scene> Setup()
    {
        var admin = await CreateAdmin();
        var (wardId, province) = await CreateWard();
        var landlord = await Landlord();
        var near = await PropertyAt(landlord, wardId, CampusLat + 0.007);
        var mid = await PropertyAt(landlord, wardId, CampusLat + 0.022);
        var far = await PropertyAt(landlord, wardId, CampusLat + 0.11);
        var campus = await Json(await Post("/api/admin/campuses", CampusBody(wardId, CampusLat), accessToken: admin));
        return new Scene(admin, landlord, wardId, province, campus.GetProperty("id").GetString()!, near, mid, far,
            await ApprovedRoom(landlord, near), await ApprovedRoom(landlord, mid), await ApprovedRoom(landlord, far));
    }

    private static object CampusBody(int wardId, double latitude) => new
    {
        schoolName = "Đại học Thử " + Guid.NewGuid().ToString("N")[..6], schoolShortName = "DHT", schoolNameEn = (string?)null,
        schoolLogoUrl = (string?)null, name = "Cơ sở chính", address = "1 Đường Thử", wardId, latitude, longitude = CampusLon,
    };

    private async Task<string> PropertyAt(string landlord, int wardId, double latitude)
    {
        var res = await Post(LandlordProperties, PropertyBody(wardId, latitude: latitude), accessToken: landlord);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await Json(res)).GetProperty("id").GetString()!;
    }

    private async Task<string> ApprovedRoom(string landlord, string propertyId, long rent = 2_500_000)
    {
        var res = await Post($"{LandlordProperties}/{propertyId}/rooms", RoomBody(rent: rent, deposit: rent), accessToken: landlord);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var id = (await Json(res)).GetProperty("id").GetString()!;
        await Approve(id);
        return id;
    }

    private Task<int?> TravelRow(string propertyId, string campusId) =>
        Api.ScalarAsync<int?>("select straight_line_meters from property_campus_travel where property_id = @p and campus_id = @c",
            ("p", Guid.Parse(propertyId)), ("c", Guid.Parse(campusId)));

    /// <summary>Dãy trọ của test khác cũng đang chờ tính; đánh dấu xong để job chỉ xử lý dãy của test này.</summary>
    private Task OnlyThesePending(params string[] propertyIds) => Api.ExecuteAsync("""
        update properties set travel_times_computed_at = case when id = any(@ids) then null else coalesce(travel_times_computed_at, now()) end
        """, ("ids", propertyIds.Select(Guid.Parse).ToArray()));

    private Task<long> OrsLogs() => Api.ScalarAsync<long>("select count(*) from external_logs where provider = 'OpenRouteService' and success");

    private Task<Application.ServiceInterfaces.TravelTimeRunResult> RunJob() =>
        Api.Services.GetRequiredService<TravelTimeJob>().RunOnceAsync(CancellationToken.None);

    private async Task<string[]> Ids(string query, bool sorted = true)
    {
        var res = await Client.GetAsync($"/api/rooms?{query}");
        var body = await Json(res);
        Assert.True(res.StatusCode == HttpStatusCode.OK, body.ToString());
        var ids = body.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetString()!);
        return sorted ? ids.Order().ToArray() : ids.ToArray();
    }
}
