using System.Net;
using RoomMate.Tests.Infrastructure;

namespace RoomMate.Tests;

/// <summary>FR-REV-01 đến FR-REV-03, BR-34, BR-35.</summary>
public sealed class ReviewTests(ApiFactory api) : ApiTestBase(api)
{
    private const string Comment = "Phòng sạch sẽ, chủ trọ thân thiện.";

    [Fact]
    public async Task Only_people_who_viewed_or_lived_in_the_room_can_review_once()
    {
        var s = await Setup();
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(Reviews(s.Room), new { rating = 5, comment = Comment })).StatusCode);

        var (tenant, tenantId) = await Tenant();
        await AssertError(await Post(Reviews(s.Room), new { rating = 5, comment = Comment }, accessToken: tenant), HttpStatusCode.Forbidden, "REVIEW_NOT_ALLOWED");
        await Viewing(s.Room, tenantId, "Confirmed");
        await AssertError(await Post(Reviews(s.Room), new { rating = 5, comment = Comment }, accessToken: tenant), HttpStatusCode.Forbidden, "REVIEW_NOT_ALLOWED");

        await Viewing(s.Room, tenantId, "Completed");
        Assert.Equal(HttpStatusCode.Created, (await Post(Reviews(s.Room), new { rating = 5, comment = Comment }, accessToken: tenant)).StatusCode);
        await AssertError(await Post(Reviews(s.Room), new { rating = 4, comment = Comment }, accessToken: tenant), HttpStatusCode.Conflict, "REVIEW_EXISTS");

        // Người từng ở phòng (đã rời lượt thuê) cũng được đánh giá.
        var (former, formerId) = await Tenant();
        await Api.ExecuteAsync("""
            with t as (
                insert into tenancies (room_id, landlord_id, created_by_id, display_name, start_date, end_date, monthly_rent, billing_day, status)
                select r.id, p.landlord_id, p.landlord_id, 'Phòng cũ', current_date - 200, current_date - 10, 2500000, 5, 'Ended'
                from rooms r join properties p on p.id = r.property_id where r.id = @room
                returning id)
            insert into tenancy_members (tenancy_id, user_id, display_name, status, joined_at, left_at)
            select id, @u, 'Người ở cũ', 'Left', current_date - 200, current_date - 10 from t
            """, ("room", Guid.Parse(s.Room)), ("u", formerId));
        Assert.Equal(HttpStatusCode.Created, (await Post(Reviews(s.Room), new { rating = 3, comment = Comment }, accessToken: former)).StatusCode);
    }

    [Fact]
    public async Task Rating_and_comment_are_validated()
    {
        var s = await Setup();
        var (tenant, tenantId) = await Tenant();
        await Viewing(s.Room, tenantId, "Completed");
        foreach (var body in new object[] { new { rating = 0, comment = Comment }, new { rating = 6, comment = Comment },
                     new { rating = 4, comment = "Quá ngắn" }, new { rating = 4, comment = new string('x', 1001) } })
            await AssertError(await Post(Reviews(s.Room), body, accessToken: tenant), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    [Fact]
    public async Task Summary_shows_average_count_and_star_distribution()
    {
        var s = await Setup();
        foreach (var rating in new[] { 5, 4, 4 })
        {
            var (tenant, id) = await Tenant();
            await Viewing(s.Room, id, "Completed");
            await Post(Reviews(s.Room), new { rating, comment = Comment }, accessToken: tenant);
        }

        var page = await Json(await Client.GetAsync(Reviews(s.Room)));
        var summary = page.GetProperty("summary");
        Assert.Equal((4.3m, 3), (summary.GetProperty("average").GetDecimal(), summary.GetProperty("count").GetInt32()));
        Assert.Equal((1, 2, 0), (summary.GetProperty("distribution").GetProperty("5").GetInt32(),
            summary.GetProperty("distribution").GetProperty("4").GetInt32(), summary.GetProperty("distribution").GetProperty("1").GetInt32()));
        Assert.Equal(3, page.GetProperty("reviews").GetProperty("items").GetArrayLength());

        // rooms.rating_average / rating_count dùng để sắp xếp tìm kiếm (BR-21) cũng được cập nhật.
        Assert.Equal(4.3m, await Api.ScalarAsync<decimal>("select rating_average from rooms where id = @id", ("id", Guid.Parse(s.Room))));
        Assert.Equal(3, await Api.ScalarAsync<int>("select rating_count from rooms where id = @id", ("id", Guid.Parse(s.Room))));
    }

    [Fact]
    public async Task Authors_edit_within_seven_days_only()
    {
        var s = await Setup();
        var (tenant, tenantId) = await Tenant();
        await Viewing(s.Room, tenantId, "Completed");
        var review = await Json(await Post(Reviews(s.Room), new { rating = 2, comment = Comment }, accessToken: tenant));
        var id = review.GetProperty("id").GetString();
        Assert.True(review.GetProperty("canEdit").GetBoolean());

        var edited = await Json(await Send(HttpMethod.Put, $"/api/reviews/{id}", new { rating = 4, comment = "Sau một tháng thấy ổn hơn." }, tenant));
        Assert.Equal(4, edited.GetProperty("rating").GetInt32());
        Assert.Equal(4.0m, await Api.ScalarAsync<decimal>("select rating_average from rooms where id = @id", ("id", Guid.Parse(s.Room))));

        var (other, _) = await Tenant();
        await AssertError(await Send(HttpMethod.Put, $"/api/reviews/{id}", new { rating = 1, comment = Comment }, other), HttpStatusCode.NotFound, "REVIEW_NOT_FOUND");

        await Api.ExecuteAsync("update reviews set created_at = created_at - interval '8 days' where id = @id", ("id", Guid.Parse(id!)));
        await AssertError(await Send(HttpMethod.Put, $"/api/reviews/{id}", new { rating = 5, comment = Comment }, tenant), HttpStatusCode.Conflict, "REVIEW_EDIT_EXPIRED");
    }

    [Fact]
    public async Task The_landlord_replies_once()
    {
        var s = await Setup();
        var (tenant, tenantId) = await Tenant();
        await Viewing(s.Room, tenantId, "Completed");
        var id = (await Json(await Post(Reviews(s.Room), new { rating = 3, comment = Comment }, accessToken: tenant))).GetProperty("id").GetString();

        Assert.Equal(HttpStatusCode.Forbidden, (await Post($"/api/reviews/{id}/reply", new { reply = "Cảm ơn" }, accessToken: tenant)).StatusCode);
        await AssertError(await Post($"/api/reviews/{id}/reply", new { reply = "Cảm ơn" }, accessToken: await Landlord()), HttpStatusCode.NotFound, "REVIEW_NOT_FOUND");
        await AssertError(await Post($"/api/reviews/{id}/reply", new { reply = " " }, accessToken: s.Landlord), HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        var replied = await Json(await Post($"/api/reviews/{id}/reply", new { reply = "Cảm ơn bạn đã góp ý!" }, accessToken: s.Landlord));
        Assert.Equal("Cảm ơn bạn đã góp ý!", replied.GetProperty("landlordReply").GetString());
        await AssertError(await Post($"/api/reviews/{id}/reply", new { reply = "Lần hai" }, accessToken: s.Landlord), HttpStatusCode.Conflict, "REVIEW_ALREADY_REPLIED");
    }

    [Fact]
    public async Task Only_admins_hide_reviews_and_hidden_ones_leave_the_average()
    {
        var s = await Setup();
        var ids = new List<string>();
        foreach (var rating in new[] { 1, 5 })
        {
            var (tenant, tenantId) = await Tenant();
            await Viewing(s.Room, tenantId, "Completed");
            ids.Add((await Json(await Post(Reviews(s.Room), new { rating, comment = Comment }, accessToken: tenant))).GetProperty("id").GetString()!);
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await Post($"/api/admin/reviews/{ids[0]}/hide", new { reason = "Spam" }, accessToken: s.Landlord)).StatusCode);
        var admin = await CreateAdmin();
        await AssertError(await Post($"/api/admin/reviews/{ids[0]}/hide", new { reason = "" }, accessToken: admin), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        Assert.Equal(HttpStatusCode.OK, (await Post($"/api/admin/reviews/{ids[0]}/hide", new { reason = "Nội dung xúc phạm" }, accessToken: admin)).StatusCode);

        var page = await Json(await Client.GetAsync(Reviews(s.Room)));
        Assert.Equal((5.0m, 1), (page.GetProperty("summary").GetProperty("average").GetDecimal(), page.GetProperty("summary").GetProperty("count").GetInt32()));
        Assert.Equal(5.0m, await Api.ScalarAsync<decimal>("select rating_average from rooms where id = @id", ("id", Guid.Parse(s.Room))));

        await Post($"/api/admin/reviews/{ids[0]}/show", null, accessToken: admin);
        Assert.Equal(3.0m, await Api.ScalarAsync<decimal>("select rating_average from rooms where id = @id", ("id", Guid.Parse(s.Room))));
        Assert.Equal(2, await Api.ScalarAsync<long>("select count(*) from audit_logs where target_type = 'Review' and target_id = @id", ("id", ids[0])));
    }

    // ---------- Helpers ----------

    private sealed record Scene(string Landlord, string Room);

    private async Task<Scene> Setup()
    {
        var (wardId, _) = await CreateWard();
        var landlord = await Landlord();
        var room = await CreateRoom(landlord, await CreateProperty(landlord, wardId));
        await Approve(room);
        return new Scene(landlord, room);
    }

    private async Task<(string Token, Guid Id)> Tenant()
    {
        var email = NewEmail();
        var token = AccessOf(await CreateVerifiedAccount(email));
        return (token, await Api.ScalarAsync<Guid>("select id from users where email = @e", ("e", email)));
    }

    /// <summary>Một lịch xem phòng ở trạng thái cho sẵn (tạo thẳng trong database cho gọn).</summary>
    private Task Viewing(string roomId, Guid tenantId, string status) => Api.ExecuteAsync("""
        insert into appointments (room_id, tenant_id, landlord_id, scheduled_at, status, confirmed_at)
        select r.id, @t, p.landlord_id, now() - interval '3 hours', @s, now() - interval '1 day'
        from rooms r join properties p on p.id = r.property_id where r.id = @room
        """, ("room", Guid.Parse(roomId)), ("t", tenantId), ("s", status));

    private static string Reviews(string roomId) => $"/api/rooms/{roomId}/reviews";
}
