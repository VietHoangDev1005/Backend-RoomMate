using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using RoomMate.Application.Services;
using RoomMate.Tests.Infrastructure;

namespace RoomMate.Tests;

public sealed class AdminTests(ApiFactory api) : ApiTestBase(api)
{
    private const string Rooms = "/api/admin/rooms";

    // ---------- Phân quyền (FR-ADM-01) ----------

    [Fact]
    public async Task Only_admins_reach_admin_endpoints()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client.GetAsync($"{Rooms}/pending")).StatusCode);
        var tenant = AccessOf(await CreateVerifiedAccount(NewEmail()));
        var landlord = await Landlord();
        foreach (var token in new[] { tenant, landlord })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, $"{Rooms}/pending", null, token)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, "/api/admin/amenities", null, token)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, $"{Rooms}/pending", null, await CreateAdmin())).StatusCode);
    }

    // ---------- Duyệt tin (FR-ADM-03, BR-11, BR-18) ----------

    [Fact]
    public async Task Queue_lists_oldest_first_with_landlord_details()
    {
        var admin = await CreateAdmin();
        var (wardId, _) = await CreateWard();
        var landlord = await Landlord();
        var propertyId = await CreateProperty(landlord, wardId);
        var first = await CreateRoom(landlord, propertyId);
        var second = await CreateRoom(landlord, propertyId);
        // Đặt mốc gửi duyệt cũ hơn mọi tin của test khác để hai tin này đứng đầu hàng chờ.
        await Api.ExecuteAsync("update rooms set submitted_at = '2000-01-01T00:00:00Z' where id = @id", ("id", Guid.Parse(first)));
        await Api.ExecuteAsync("update rooms set submitted_at = '2000-01-02T00:00:00Z' where id = @id", ("id", Guid.Parse(second)));

        var page = await Json(await Send(HttpMethod.Get, $"{Rooms}/pending", null, admin));
        var items = page.GetProperty("items");
        Assert.Equal(first, items[0].GetProperty("room").GetProperty("id").GetString());
        Assert.Equal(second, items[1].GetProperty("room").GetProperty("id").GetString());
        Assert.True(page.GetProperty("totalCount").GetInt32() >= 2);
        Assert.Equal("Test User", items[0].GetProperty("landlord").GetProperty("fullName").GetString());
        Assert.Equal("Nhà trọ Hoa Sen", items[0].GetProperty("property").GetProperty("name").GetString());
        Assert.Equal(0, items[0].GetProperty("changes").GetArrayLength());
    }

    [Fact]
    public async Task Approve_needs_the_reviewed_version_and_is_logged()
    {
        var admin = await CreateAdmin();
        var (landlord, roomId) = await PendingRoom();
        var seen = await Version(admin, roomId);

        await AssertError(await Post($"{Rooms}/{roomId}/approve", new { }, accessToken: admin), HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        // Chủ trọ sửa sau khi Admin mở tin: duyệt bản cũ bị chặn.
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Put, $"/api/landlord/rooms/{roomId}", RoomBody(rent: 2_600_000), landlord)).StatusCode);
        await AssertError(await Post($"{Rooms}/{roomId}/approve", new { updatedAt = seen }, accessToken: admin), HttpStatusCode.Conflict, "ROOM_CHANGED");

        var approved = await Json(await Post($"{Rooms}/{roomId}/approve", new { updatedAt = await Version(admin, roomId) }, accessToken: admin));
        Assert.Equal("Approved", approved.GetProperty("room").GetProperty("approvalStatus").GetString());
        Assert.NotNull(await Api.ScalarAsync<string>("select approved_snapshot::text from rooms where id = @id", ("id", Guid.Parse(roomId))));
        Assert.Equal(1, await AuditCount(roomId, "ApproveRoom"));

        await AssertError(await Post($"{Rooms}/{roomId}/approve", new { updatedAt = await Version(admin, roomId) }, accessToken: admin),
            HttpStatusCode.Conflict, "ROOM_NOT_PENDING");
    }

    [Fact]
    public async Task Reject_needs_listed_reasons_and_the_landlord_sees_them()
    {
        var admin = await CreateAdmin();
        var (landlord, roomId) = await PendingRoom();
        var seen = await Version(admin, roomId);

        await AssertError(await Post($"{Rooms}/{roomId}/reject", new { updatedAt = seen, reasons = Array.Empty<string>() }, accessToken: admin),
            HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        await AssertError(await Post($"{Rooms}/{roomId}/reject", new { updatedAt = seen, reasons = new[] { "TooExpensive" } }, accessToken: admin),
            HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        var rejected = await Post($"{Rooms}/{roomId}/reject",
            new { updatedAt = seen, reasons = new[] { "wrongphotos", "Duplicate", "WrongPhotos" }, note = "Ảnh bị mờ" }, accessToken: admin);
        Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);

        var mine = await Json(await Send(HttpMethod.Get, $"/api/landlord/rooms/{roomId}", null, landlord));
        Assert.Equal("Rejected", mine.GetProperty("approvalStatus").GetString());
        Assert.Equal(["WrongPhotos", "Duplicate"], mine.GetProperty("rejectionReasons").EnumerateArray().Select(r => r.GetString()!).ToArray());
        Assert.Equal("Ảnh bị mờ", mine.GetProperty("rejectionNote").GetString());
        Assert.Equal(1, await AuditCount(roomId, "RejectRoom"));
    }

    [Fact]
    public async Task Edited_listing_shows_what_changed_since_approval()
    {
        var admin = await CreateAdmin();
        var (landlord, roomId) = await PendingRoom();
        await Post($"{Rooms}/{roomId}/approve", new { updatedAt = await Version(admin, roomId) }, accessToken: admin);

        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Put, $"/api/landlord/rooms/{roomId}", RoomBody(rent: 3_100_000), landlord)).StatusCode);
        var review = await Json(await Send(HttpMethod.Get, $"{Rooms}/{roomId}", null, admin));
        var change = Assert.Single(review.GetProperty("changes").EnumerateArray());
        Assert.Equal("monthlyRent", change.GetProperty("field").GetString());
        Assert.Equal("2500000", change.GetProperty("approved").GetString());
        Assert.Equal("3100000", change.GetProperty("current").GetString());
    }

    [Fact]
    public async Task Suspend_and_reopen_follow_the_rules()
    {
        var admin = await CreateAdmin();
        var (landlord, roomId) = await PendingRoom();

        await AssertError(await Post($"{Rooms}/{roomId}/suspend", new { reason = "Spam" }, accessToken: admin), HttpStatusCode.Conflict, "ROOM_NOT_APPROVED");
        await Post($"{Rooms}/{roomId}/approve", new { updatedAt = await Version(admin, roomId) }, accessToken: admin);
        await AssertError(await Post($"{Rooms}/{roomId}/suspend", new { reason = " " }, accessToken: admin), HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        var suspended = await Json(await Post($"{Rooms}/{roomId}/suspend", new { reason = "Reported as fake" }, accessToken: admin));
        Assert.Equal("Suspended", suspended.GetProperty("room").GetProperty("approvalStatus").GetString());
        var reopened = await Json(await Post($"{Rooms}/{roomId}/reopen", null, accessToken: admin));
        Assert.Equal("Approved", reopened.GetProperty("room").GetProperty("approvalStatus").GetString());
        await AssertError(await Post($"{Rooms}/{roomId}/reopen", null, accessToken: admin), HttpStatusCode.Conflict, "ROOM_NOT_SUSPENDED");

        // Sửa giá trong lúc bị tạm ẩn: mở lại thì phải duyệt lại (BR-11).
        await Post($"{Rooms}/{roomId}/suspend", new { reason = "Check again" }, accessToken: admin);
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Put, $"/api/landlord/rooms/{roomId}", RoomBody(rent: 2_900_000), landlord)).StatusCode);
        var back = await Json(await Post($"{Rooms}/{roomId}/reopen", null, accessToken: admin));
        Assert.Equal("PendingReview", back.GetProperty("room").GetProperty("approvalStatus").GetString());
        Assert.Equal(2, await AuditCount(roomId, "SuspendRoom"));
    }

    // ---------- Danh mục (FR-ADM-07, BR-81, BR-83) ----------

    [Fact]
    public async Task Amenities_are_managed_and_hidden_not_deleted()
    {
        var admin = await CreateAdmin();
        var code = "test_" + Guid.NewGuid().ToString("N")[..8];
        var body = new { code, nameVi = "Ban công", nameEn = "Balcony", icon = "balcony", sortOrder = 50 };

        var created = await Post("/api/admin/amenities", body, accessToken: admin);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await Json(created)).GetProperty("id").GetInt32();
        await AssertError(await Post("/api/admin/amenities", body, accessToken: admin), HttpStatusCode.Conflict, "DUPLICATE_RECORD");
        await AssertError(await Post("/api/admin/amenities", body with { code = "Bad Code!" }, accessToken: admin), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        await AssertError(await Send(HttpMethod.Put, $"/api/admin/amenities/{id}", body with { code = code + "x" }, admin), HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        var renamed = await Json(await Send(HttpMethod.Put, $"/api/admin/amenities/{id}", body with { nameVi = "Ban công rộng" }, admin));
        Assert.Equal("Ban công rộng", renamed.GetProperty("nameVi").GetString());

        Assert.Contains((await Json(await Client.GetAsync("/api/amenities"))).EnumerateArray(), a => a.GetProperty("id").GetInt32() == id);
        await Send(HttpMethod.Patch, $"/api/admin/amenities/{id}/visibility", new { isHidden = true }, admin);
        Assert.DoesNotContain((await Json(await Client.GetAsync("/api/amenities"))).EnumerateArray(), a => a.GetProperty("id").GetInt32() == id);
        Assert.Contains((await Json(await Send(HttpMethod.Get, "/api/admin/amenities", null, admin))).EnumerateArray(),
            a => a.GetProperty("id").GetInt32() == id && a.GetProperty("isHidden").GetBoolean());
        Assert.Equal(3, await Api.ScalarAsync<long>("select count(*) from audit_logs where target_type = 'Amenity' and target_id = @c", ("c", code)));
    }

    [Fact]
    public async Task Campuses_are_searchable_without_accents_and_can_be_hidden()
    {
        var admin = await CreateAdmin();
        var (wardId, _) = await CreateWard();
        var school = "Đại học Bách Khoa " + Guid.NewGuid().ToString("N")[..6];
        var body = new
        {
            schoolName = school, schoolShortName = "HCMUT", schoolNameEn = "University of Technology", schoolLogoUrl = (string?)null,
            name = "Cơ sở Lý Thường Kiệt", address = "268 Lý Thường Kiệt", wardId, latitude = 10.7726, longitude = 106.6576,
        };

        await AssertError(await Post("/api/admin/campuses", body with { latitude = 48.85 }, accessToken: admin), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        await AssertError(await Post("/api/admin/campuses", body with { wardId = int.MaxValue }, accessToken: admin), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        var created = await Post("/api/admin/campuses", body, accessToken: admin);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await Json(created)).GetProperty("id").GetString();

        var suffix = school[^6..];
        var found = await Json(await Client.GetAsync($"/api/campuses?q=bach khoa {suffix}"));
        Assert.Equal(id, Assert.Single(found.EnumerateArray()).GetProperty("id").GetString());

        var moved = await Json(await Send(HttpMethod.Put, $"/api/admin/campuses/{id}", body with { latitude = 10.88 }, admin));
        Assert.Equal(10.88, moved.GetProperty("latitude").GetDouble());

        await Send(HttpMethod.Patch, $"/api/admin/campuses/{id}/visibility", new { isHidden = true }, admin);
        Assert.Empty((await Json(await Client.GetAsync($"/api/campuses?q={suffix}"))).EnumerateArray());
        Assert.Single((await Json(await Send(HttpMethod.Get, $"/api/admin/campuses?q={suffix}", null, admin))).EnumerateArray());
    }

    [Fact]
    public async Task Campus_csv_import_is_all_or_nothing_and_updates_on_reimport()
    {
        var admin = await CreateAdmin();
        var (wardId, _) = await CreateWard();
        var wardCode = "L" + wardId;
        var school = "Trường Thử " + Guid.NewGuid().ToString("N")[..6];
        const string header = "school_name,school_short_name,school_name_en,campus_name,address,ward_code,latitude,longitude";
        var good = $""""
            {header}
            {school},TT,Test School,Cơ sở 1,"12 Lê Lợi, Phường 1",{wardCode},10.77,106.70
            {school},TT,Test School,Cơ sở 2,"Số 5 ""Khu A""",{wardCode},10.80,106.71
            """";

        await AssertError(await Upload("name,address\nA,B"), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        var badRow = await AssertError(await Upload(good + $"\n{school},TT,,Cơ sở 3,Địa chỉ,NOPE,10.8,106.7"), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        Assert.True(badRow.GetProperty("errors").TryGetProperty("ward_code NOPE", out _));
        Assert.Equal(0, await CampusCount(school));

        var first = await Json(await Upload(good));
        Assert.Equal((2, 0), (first.GetProperty("created").GetInt32(), first.GetProperty("updated").GetInt32()));
        Assert.Equal("Số 5 \"Khu A\"", await Api.ScalarAsync<string>("select address from campuses where school_name = @s and name = 'Cơ sở 2'", ("s", school)));

        var again = await Json(await Upload(good.Replace("10.77", "10.78")));
        Assert.Equal((0, 2), (again.GetProperty("created").GetInt32(), again.GetProperty("updated").GetInt32()));
        Assert.Equal(2, await CampusCount(school));

        Task<HttpResponseMessage> Upload(string csv)
        {
            var content = new MultipartFormDataContent();
            var file = new ByteArrayContent(Encoding.UTF8.GetBytes(csv));
            file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
            content.Add(file, "file", "campuses.csv");
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/admin/campuses/import") { Content = content };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", admin);
            return Client.SendAsync(request);
        }
    }

    [Theory]
    [InlineData("a,b\r\nc,d", "a|b;c|d")]
    [InlineData("﻿a,\"b,c\"\n\"say \"\"hi\"\"\",", "a|b,c;say \"hi\"|")]
    [InlineData("a\n\nb\n", "a;b")]
    [InlineData("\"line1\nline2\",x", "line1\nline2|x")]
    public void Csv_parser_handles_quotes_and_line_breaks(string csv, string expected) =>
        Assert.Equal(expected, string.Join(";", CsvParser.Parse(csv).Select(r => string.Join("|", r))));

    [Fact]
    public void Csv_parser_rejects_an_unclosed_quote() => Assert.Throws<FormatException>(() => CsvParser.Parse("a,\"b"));

    // ---------- Helpers ----------

    private async Task<(string Landlord, string RoomId)> PendingRoom()
    {
        var (wardId, _) = await CreateWard();
        var landlord = await Landlord();
        return (landlord, await CreateRoom(landlord, await CreateProperty(landlord, wardId)));
    }

    private async Task<JsonElement> Version(string admin, string roomId) =>
        (await Json(await Send(HttpMethod.Get, $"{Rooms}/{roomId}", null, admin))).GetProperty("room").GetProperty("updatedAt");

    private Task<long> AuditCount(string roomId, string action) =>
        Api.ScalarAsync<long>("select count(*) from audit_logs where target_type = 'Room' and target_id = @id and action = @a",
            ("id", roomId), ("a", action));

    private Task<long> CampusCount(string school) =>
        Api.ScalarAsync<long>("select count(*) from campuses where school_name = @s", ("s", school));
}
