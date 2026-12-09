using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Presentation.BackgroundServices;
using RoomMate.Tests.Infrastructure;

namespace RoomMate.Tests;

/// <summary>
/// FR-RM-01 đến FR-RM-08, BR-36, BR-40 đến BR-45. Mỗi test tự tạo người dùng, tỉnh, xã/phường và trường riêng.
/// Đồng hồ FakeTimeProvider dùng chung và chỉ tiến; hồ sơ tạo qua API lấy created_at/updated_at từ đồng hồ này.
/// </summary>
public sealed class RoommateTests(ApiFactory api) : ApiTestBase(api)
{
    private const string Profile = "/api/roommates/profile";
    private const string Suggestions = "/api/roommates/suggestions";
    private static readonly DateOnly BirthDate = new(2004, 5, 10);
    private static int _areas;

    // ----- FR-RM-01, FR-RM-02, FR-RM-06 -----

    [Fact]
    public async Task Profile_needs_a_tenant_with_avatar_and_gender_and_valid_fields()
    {
        var area = await NewArea();
        var other = await NewArea();

        // Chỉ người thuê; thiếu ảnh đại diện hoặc giới tính thì 409.
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Put, Profile, Body(area.Wards[..1]), await Landlord())).StatusCode);
        var noAvatar = await NewTenant(avatar: false);
        await AssertError(await Send(HttpMethod.Put, Profile, Body(area.Wards[..1]), noAvatar.Token), HttpStatusCode.Conflict, "PROFILE_INCOMPLETE");
        var noGender = await NewTenant(gender: null);
        await AssertError(await Send(HttpMethod.Put, Profile, Body(area.Wards[..1]), noGender.Token), HttpStatusCode.Conflict, "PROFILE_INCOMPLETE");

        var me = await NewTenant();
        await AssertError(await Send(HttpMethod.Get, Profile, null, me.Token), HttpStatusCode.NotFound, "ROOMMATE_PROFILE_NOT_FOUND");

        var sixWards = new[] { area.Wards[0], area.Wards[1], area.Wards[2], other.Wards[0], other.Wards[1], other.Wards[2] };
        foreach (var (body, field) in new (object, string)[]
                 {
                     (Body(area.Wards[..1], budgetMin: 400_000), "budgetMin"),
                     (Body(area.Wards[..1], budgetMax: 25_000_000), "budgetMax"),
                     (Body(area.Wards[..1], budgetMin: 3_000_000, budgetMax: 2_000_000), "budgetMax"),
                     (Body(sixWards), "preferredWardIds"),
                     (Body([area.Wards[0], area.Wards[0]]), "preferredWardIds"),
                     (Body([area.Wards[0], other.Wards[0]]), "preferredWardIds"),
                     (Body([]), "preferredWardIds"),
                     (Body([999_999_999]), "preferredWardIds"),
                     (Body(area.Wards[..1], campusId: other.Campus), "campusId"),
                     (Body([], campusId: Guid.NewGuid()), "campusId"),
                     (Body(area.Wards[..1], moveInDays: -1), "moveInDate"),
                     (Body(area.Wards[..1], cleanliness: 6), "cleanliness"),
                     (Body(area.Wards[..1], noise: 0), "noiseTolerance"),
                     (Body(area.Wards[..1], preferredGender: "Robot"), "preferredGender"),
                     (Body(area.Wards[..1], sleep: "Never"), "sleepSchedule"),
                     (Body(area.Wards[..1], guests: "Always"), "guestFrequency"),
                     (Body(area.Wards[..1], bio: new string('a', 1001)), "bio"),
                     // Giới thiệu hiện trước khi chấp nhận lời mời: không cho ghi cách liên lạc riêng.
                     (Body(area.Wards[..1], bio: "Liên hệ mình qua số 0901 234 567 hoặc zalo nhé"), "bio"),
                     (Body(area.Wards[..1], bio: "Nhắn mình qua +84901234567"), "bio"),
                     (Body(area.Wards[..1], bio: "Email mình: ha.tran@gmail.com"), "bio"),
                     (Body(area.Wards[..1], bio: "Facebook: https://facebook.com/ha.tran"), "bio"),
                     (Body(area.Wards[..1], roomId: Guid.NewGuid(), tenancyId: Guid.NewGuid()), "roomId"),
                     (Body(area.Wards[..1], roomId: Guid.NewGuid()), "roomId"),
                     (Body(area.Wards[..1], tenancyId: Guid.NewGuid()), "tenancyId"),
                 })
        {
            var error = await AssertError(await Send(HttpMethod.Put, Profile, body, me.Token), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
            Assert.True(error.GetProperty("errors").TryGetProperty(field, out _), $"Expected an error for {field}: {error}");
        }

        // Chỉ chọn trường: tỉnh lấy theo trường. Tạo thì bật luôn.
        var created = await SaveProfile(me, Body([], campusId: area.Campus, bio: "  Sinh viên năm 3, thích yên tĩnh.  "));
        Assert.True(created.GetProperty("isActive").GetBoolean());
        Assert.False(created.GetProperty("isSuspended").GetBoolean());
        Assert.Equal(area.Province, created.GetProperty("provinceCode").GetString());
        Assert.Equal("Sinh viên năm 3, thích yên tĩnh.", created.GetProperty("bio").GetString());
        Assert.Equal(area.Campus.ToString(), created.GetProperty("campus").GetProperty("id").GetString());

        // Sửa (200): trường và xã/phường cùng tỉnh.
        var updated = await SaveProfile(me, Body(area.Wards[..2], campusId: area.Campus, budgetMin: 1_500_000), HttpStatusCode.OK);
        Assert.Equal(2, updated.GetProperty("preferredWards").GetArrayLength());
        Assert.Equal(1_500_000, updated.GetProperty("budgetMin").GetInt64());
        Assert.False(updated.GetProperty("hasRoom").GetBoolean());
        var mine = await Json(await Send(HttpMethod.Get, Profile, null, me.Token));
        Assert.Equal(area.Wards[1], mine.GetProperty("preferredWards")[1].GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task Profiles_attach_a_visible_room_or_a_tenancy_the_user_lives_in()
    {
        var area = await NewArea();
        var landlord = await Landlord();
        var property = await CreateProperty(landlord, area.Wards[0]);
        var listed = await CreateRoom(landlord, property);
        var pending = await CreateRoom(landlord, property);
        await Approve(listed);

        var viewer = await NewTenant();
        await SaveProfile(viewer, Body(area.Wards[..1]));
        var withRoom = await NewTenant();

        // Tin chưa duyệt không gắn được; tin đang hiển thị thì được.
        var error = await AssertError(await Send(HttpMethod.Put, Profile, Body(area.Wards[..1], roomId: Guid.Parse(pending)), withRoom.Token),
            HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        Assert.True(error.GetProperty("errors").TryGetProperty("roomId", out _));
        Assert.True((await SaveProfile(withRoom, Body(area.Wards[..1], roomId: Guid.Parse(listed)))).GetProperty("hasRoom").GetBoolean());

        var card = (await Json(await Send(HttpMethod.Get, $"/api/roommates/{withRoom.Id}", null, viewer.Token))).GetProperty("room");
        Assert.Equal(listed, card.GetProperty("roomId").GetString());
        Assert.Equal(2_500_000, card.GetProperty("monthlyRent").GetInt64());
        Assert.Equal("Phường Thử 1", card.GetProperty("wardName").GetString());
        Assert.StartsWith("https://", card.GetProperty("coverImageUrl").GetString());

        // Tin không còn hiển thị: chi tiết vẫn mở được, chỉ không có thẻ phòng; sửa hồ sơ giữ phòng cũ không lỗi.
        await Api.ExecuteAsync("update rooms set status = 'Rented' where id = @id", ("id", Guid.Parse(listed)));
        Assert.Equal(JsonValueKind.Null,
            (await Json(await Send(HttpMethod.Get, $"/api/roommates/{withRoom.Id}", null, viewer.Token))).GetProperty("room").ValueKind);
        await SaveProfile(withRoom, Body(area.Wards[..1], roomId: Guid.Parse(listed), bio: "Còn một chỗ"), HttpStatusCode.OK);

        // Lượt thuê: chỉ thành viên đang ở mới gắn được.
        var other = await CreateRoom(landlord, property);
        await Approve(other);
        await CreateActiveTenancy(other);
        var tenancyId = await Api.ScalarAsync<Guid>("select id from tenancies where room_id = @r", ("r", Guid.Parse(other)));
        var member = await NewTenant();
        await SaveProfile(member, Body(area.Wards[..1]));
        error = await AssertError(await Send(HttpMethod.Put, Profile, Body(area.Wards[..1], tenancyId: tenancyId), member.Token),
            HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        Assert.True(error.GetProperty("errors").TryGetProperty("tenancyId", out _));

        await Api.ExecuteAsync("""
            insert into tenancy_members (tenancy_id, user_id, display_name, status, joined_at) values (@t, @u, 'Bạn ở ghép', 'Active', current_date)
            """, ("t", tenancyId), ("u", member.Id));
        Assert.True((await SaveProfile(member, Body(area.Wards[..1], tenancyId: tenancyId), HttpStatusCode.OK)).GetProperty("hasRoom").GetBoolean());
        var tenancyCard = (await Json(await Send(HttpMethod.Get, $"/api/roommates/{member.Id}", null, viewer.Token))).GetProperty("room");
        Assert.Equal(tenancyId.ToString(), tenancyCard.GetProperty("tenancyId").GetString());
        Assert.Equal(other, tenancyCard.GetProperty("roomId").GetString());
        Assert.Equal("Phòng A101", tenancyCard.GetProperty("title").GetString());

        // Rời phòng: hồ sơ vẫn xem được, không còn thẻ phòng.
        await Api.ExecuteAsync("update tenancy_members set status = 'Left', left_at = joined_at where user_id = @u", ("u", member.Id));
        Assert.Equal(JsonValueKind.Null,
            (await Json(await Send(HttpMethod.Get, $"/api/roommates/{member.Id}", null, viewer.Token))).GetProperty("room").ValueKind);
    }

    [Fact]
    public async Task Turning_a_profile_off_and_on_rechecks_avatar_and_gender_but_not_suspension()
    {
        var area = await NewArea();
        var me = await NewTenant();
        await SaveProfile(me, Body(area.Wards[..1]));

        var off = await Json(await Send(HttpMethod.Patch, $"{Profile}/active", new { isActive = false }, me.Token));
        Assert.False(off.GetProperty("isActive").GetBoolean());
        Assert.NotEqual(JsonValueKind.Null, off.GetProperty("deactivatedAt").ValueKind);
        await AssertError(await Send(HttpMethod.Get, Suggestions, null, me.Token), HttpStatusCode.Conflict, "ROOMMATE_PROFILE_REQUIRED");
        // Sửa hồ sơ không tự bật lại.
        Assert.False((await SaveProfile(me, Body(area.Wards[..1], bio: "Đổi giới thiệu"), HttpStatusCode.OK)).GetProperty("isActive").GetBoolean());
        await AssertError(await Send(HttpMethod.Patch, $"{Profile}/active", new { }, me.Token), HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        // BR-40 kiểm tra lại khi bật.
        await Api.ExecuteAsync("update users set avatar_url = null where id = @id", ("id", me.Id));
        await AssertError(await Send(HttpMethod.Patch, $"{Profile}/active", new { isActive = true }, me.Token), HttpStatusCode.Conflict, "PROFILE_INCOMPLETE");
        await Api.ExecuteAsync("update users set avatar_url = 'https://res.cloudinary.com/demo/image/upload/a.jpg' where id = @id", ("id", me.Id));
        var on = await Json(await Send(HttpMethod.Patch, $"{Profile}/active", new { isActive = true }, me.Token));
        Assert.True(on.GetProperty("isActive").GetBoolean());
        Assert.Equal(JsonValueKind.Null, on.GetProperty("deactivatedAt").ValueKind);
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, Suggestions, null, me.Token)).StatusCode);

        // Bị tạm ẩn: vẫn bật được nhưng không xem gợi ý được cho tới khi Admin gỡ tạm ẩn.
        await Api.ExecuteAsync("update roommate_profiles set suspended_at = now() where user_id = @id", ("id", me.Id));
        var suspended = await Json(await Send(HttpMethod.Patch, $"{Profile}/active", new { isActive = true }, me.Token));
        Assert.True(suspended.GetProperty("isActive").GetBoolean());
        Assert.True(suspended.GetProperty("isSuspended").GetBoolean());
        await AssertError(await Send(HttpMethod.Get, Suggestions, null, me.Token), HttpStatusCode.Conflict, "ROOMMATE_PROFILE_REQUIRED");
    }

    // ----- FR-RM-03, FR-RM-04, FR-RM-07 -----

    [Fact]
    public async Task Suggestions_hold_only_hard_filter_matches_ranked_by_score_without_private_fields()
    {
        var area = await NewArea();
        var elsewhere = await NewArea();
        var viewer = await NewTenant();
        await SaveProfile(viewer, Body(area.Wards[..1], campusId: area.Campus));

        // Qua lọc cứng: điểm 100 (chung xã/phường), 90 (cùng trường, giờ ngủ lệch 1 bậc), 85 (giới tính Other, hút thuốc).
        var best = await NewTenant(gender: "Female");
        await SaveProfile(best, Body(area.Wards[..1]));
        var good = await NewTenant();
        await SaveProfile(good, Body(area.Wards[2..3], campusId: area.Campus, sleep: "Early"));
        var ok = await NewTenant(gender: "Other");
        await SaveProfile(ok, Body(area.Wards[..2], budgetMin: 2_500_000, smokes: true));

        // Không qua lọc cứng hoặc bị loại.
        var femaleOnly = await NewTenant(gender: "Female");
        await SaveProfile(femaleOnly, Body(area.Wards[..1], preferredGender: "Female"));
        var pricey = await NewTenant();
        await SaveProfile(pricey, Body(area.Wards[..1], budgetMin: 3_500_000, budgetMax: 5_000_000));
        var farAway = await NewTenant();
        await SaveProfile(farAway, Body(elsewhere.Wards[..1]));
        var otherWard = await NewTenant();
        await SaveProfile(otherWard, Body(area.Wards[1..2]));
        var off = await NewTenant();
        await SaveProfile(off, Body(area.Wards[..1]));
        await Send(HttpMethod.Patch, $"{Profile}/active", new { isActive = false }, off.Token);
        var suspended = await NewTenant();
        await SaveProfile(suspended, Body(area.Wards[..1]));
        await Api.ExecuteAsync("update roommate_profiles set suspended_at = now() where user_id = @id", ("id", suspended.Id));
        var locked = await NewTenant();
        await SaveProfile(locked, Body(area.Wards[..1]));
        await Api.ExecuteAsync("update users set status = 'Locked', lock_reason = 'Spam', locked_at = now() where id = @id", ("id", locked.Id));
        var iBlocked = await NewTenant();
        await SaveProfile(iBlocked, Body(area.Wards[..1]));
        Assert.Equal(HttpStatusCode.OK, (await Post($"/api/users/{iBlocked.Id}/block", null, accessToken: viewer.Token)).StatusCode);
        var blocksMe = await NewTenant();
        await SaveProfile(blocksMe, Body(area.Wards[..1]));
        Assert.Equal(HttpStatusCode.OK, (await Post($"/api/users/{viewer.Id}/block", null, accessToken: blocksMe.Token)).StatusCode);
        var hidden = await NewTenant();
        await SaveProfile(hidden, Body(area.Wards[..1]));
        Assert.Equal(HttpStatusCode.OK, (await Post($"/api/roommates/{hidden.Id}/hide", null, accessToken: viewer.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post($"/api/roommates/{hidden.Id}/hide", null, accessToken: viewer.Token)).StatusCode);

        var res = await Send(HttpMethod.Get, Suggestions, null, viewer.Token);
        var raw = await res.Content.ReadAsStringAsync();
        var page = await Json(res);
        var items = page.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal([best.Id, good.Id, ok.Id], items.Select(i => i.GetProperty("userId").GetGuid()));
        Assert.Equal([100, 90, 85], items.Select(i => i.GetProperty("score").GetInt32()));
        Assert.Equal((3, 20), (page.GetProperty("totalCount").GetInt32(), page.GetProperty("pageSize").GetInt32()));
        Assert.Equal(ExpectedAge(), items[0].GetProperty("age").GetInt32());
        Assert.Equal("Female", items[0].GetProperty("gender").GetString());
        Assert.Equal(JsonValueKind.Null, items[0].GetProperty("campus").ValueKind);
        Assert.Equal("Cơ sở chính", items[1].GetProperty("campus").GetProperty("name").GetString());
        AssertNoPrivateFields(raw, best, good, ok);

        // Bộ lọc thêm và phân trang.
        Assert.Equal([good.Id], await SuggestedIds(viewer, $"?campusId={area.Campus}"));
        Assert.Equal([best.Id, good.Id], await SuggestedIds(viewer, "?budgetMax=2400000"));
        Assert.Empty(await SuggestedIds(viewer, "?hasRoom=true"));
        Assert.Empty(await SuggestedIds(viewer, "?page=2"));
        await AssertError(await Send(HttpMethod.Get, $"{Suggestions}?budgetMin=3000000&budgetMax=2000000", null, viewer.Token),
            HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        // FR-RM-07: danh sách đã ẩn; bỏ ẩn thì hiện lại.
        var hiddenList = await Json(await Send(HttpMethod.Get, "/api/roommates/hidden", null, viewer.Token));
        Assert.Equal(hidden.Id, Assert.Single(hiddenList.EnumerateArray()).GetProperty("user").GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Delete, $"/api/roommates/{hidden.Id}/hide", null, viewer.Token)).StatusCode);
        Assert.Contains(hidden.Id, await SuggestedIds(viewer, ""));
        await AssertError(await Post($"/api/roommates/{viewer.Id}/hide", null, accessToken: viewer.Token), HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        // Người không có hồ sơ thì không xem gợi ý được.
        var stranger = await NewTenant();
        await AssertError(await Send(HttpMethod.Get, Suggestions, null, stranger.Token), HttpStatusCode.Conflict, "ROOMMATE_PROFILE_REQUIRED");
    }

    [Fact]
    public async Task Detail_shows_the_score_breakdown_and_hides_blocked_hidden_or_inactive_profiles()
    {
        var area = await NewArea();
        var viewer = await NewTenant();
        await SaveProfile(viewer, Body(area.Wards[..1]));
        var them = await NewTenant(gender: "Female");
        await SaveProfile(them, Body(area.Wards[..2], sleep: "Early", noise: 4, bio: "Thích nấu ăn"));

        var res = await Send(HttpMethod.Get, $"/api/roommates/{them.Id}", null, viewer.Token);
        var raw = await res.Content.ReadAsStringAsync();
        var detail = await Json(res);
        // 100 - 10 (giờ ngủ lệch 1 bậc) - 2,5 (chịu ồn lệch 1) = 87,5 → 88.
        Assert.Equal(88, detail.GetProperty("score").GetInt32());
        Assert.Equal("Thích nấu ăn", detail.GetProperty("bio").GetString());
        Assert.Equal(ExpectedAge(), detail.GetProperty("age").GetInt32());
        Assert.Equal(2, detail.GetProperty("preferredWards").GetArrayLength());
        var lines = detail.GetProperty("breakdown").EnumerateArray().ToDictionary(l => l.GetProperty("criterion").GetString()!);
        Assert.Equal(["SleepSchedule", "Cleanliness", "Smoking", "Pets", "NoiseTolerance", "GuestFrequency", "Budget", "MoveInDate"], lines.Keys);
        Assert.Equal((10m, 20, "Normal", "Early", false), Line(lines["SleepSchedule"]));
        Assert.Equal((7.5m, 10, "3", "4", false), Line(lines["NoiseTolerance"]));
        Assert.Equal((20m, 20, "3", "3", true), Line(lines["Cleanliness"]));
        AssertNoPrivateFields(raw, them);

        // Không bắt buộc qua lọc cứng để xem chi tiết: ngân sách rời nhau được 0 điểm ngân sách.
        var rich = await NewTenant();
        await SaveProfile(rich, Body(area.Wards[..1], budgetMin: 8_000_000, budgetMax: 9_000_000));
        var richDetail = await Json(await Send(HttpMethod.Get, $"/api/roommates/{rich.Id}", null, viewer.Token));
        Assert.Equal(90, richDetail.GetProperty("score").GetInt32());

        // Ẩn, chặn (cả hai chiều), tắt hồ sơ, xem chính mình: 404.
        await Post($"/api/roommates/{them.Id}/hide", null, accessToken: viewer.Token);
        await AssertError(await Send(HttpMethod.Get, $"/api/roommates/{them.Id}", null, viewer.Token), HttpStatusCode.NotFound, "ROOMMATE_PROFILE_NOT_FOUND");
        await Send(HttpMethod.Delete, $"/api/roommates/{them.Id}/hide", null, viewer.Token);
        await Post($"/api/users/{viewer.Id}/block", null, accessToken: them.Token);
        await AssertError(await Send(HttpMethod.Get, $"/api/roommates/{them.Id}", null, viewer.Token), HttpStatusCode.NotFound, "ROOMMATE_PROFILE_NOT_FOUND");
        await AssertError(await Send(HttpMethod.Get, $"/api/roommates/{viewer.Id}", null, them.Token), HttpStatusCode.NotFound, "ROOMMATE_PROFILE_NOT_FOUND");
        await Send(HttpMethod.Delete, $"/api/users/{viewer.Id}/block", null, them.Token);
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, $"/api/roommates/{them.Id}", null, viewer.Token)).StatusCode);
        await Send(HttpMethod.Patch, $"{Profile}/active", new { isActive = false }, them.Token);
        await AssertError(await Send(HttpMethod.Get, $"/api/roommates/{them.Id}", null, viewer.Token), HttpStatusCode.NotFound, "ROOMMATE_PROFILE_NOT_FOUND");
        await AssertError(await Send(HttpMethod.Get, $"/api/roommates/{viewer.Id}", null, viewer.Token), HttpStatusCode.NotFound, "ROOMMATE_PROFILE_NOT_FOUND");

        // Người xem phải có hồ sơ đang bật.
        await AssertError(await Send(HttpMethod.Get, $"/api/roommates/{rich.Id}", null, them.Token), HttpStatusCode.Conflict, "ROOMMATE_PROFILE_REQUIRED");
    }

    // ----- FR-RM-05 -----

    [Fact]
    public async Task Invitations_become_a_chat_only_after_they_are_accepted()
    {
        var area = await NewArea();
        var a = await NewTenant();
        var b = await NewTenant(gender: "Female");
        await SaveProfile(a, Body(area.Wards[..1]));
        await SaveProfile(b, Body(area.Wards[..1]));

        await AssertError(await Post($"/api/roommates/{b.Id}/invitations", new { message = new string('x', 501) }, accessToken: a.Token),
            HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        // Người nhận đọc được lời nhắn trước khi chấp nhận: không cho gửi kèm số điện thoại, email hay link.
        foreach (var contact in new[] { "Gọi mình 0901.234.567 nhé", "Mail mình ha@gmail.com", "Zalo: zalo.me/0901234567" })
        {
            var error = await AssertError(await Post($"/api/roommates/{b.Id}/invitations", new { message = contact }, accessToken: a.Token),
                HttpStatusCode.BadRequest, "VALIDATION_FAILED");
            Assert.True(error.GetProperty("errors").TryGetProperty("message", out _), $"Expected a message error for \"{contact}\": {error}");
        }
        var sent = await Post($"/api/roommates/{b.Id}/invitations", new { message = "  Mình cũng học gần đây, ở ghép nhé?  " }, accessToken: a.Token);
        Assert.Equal(HttpStatusCode.Created, sent.StatusCode);
        var invitation = await Json(sent);
        var conversationId = invitation.GetProperty("conversationId").GetString()!;
        Assert.Equal("Mình cũng học gần đây, ở ghép nhé?", invitation.GetProperty("message").GetString());
        Assert.Equal(b.Id, invitation.GetProperty("user").GetProperty("userId").GetGuid());
        Assert.Equal(1, await CountNotifications(b, "RoommateInvitation"));

        // Mời lại, mời ngược lại.
        await AssertError(await Post($"/api/roommates/{b.Id}/invitations", null, accessToken: a.Token), HttpStatusCode.Conflict, "ROOMMATE_INVITATION_PENDING");
        var received = await AssertError(await Post($"/api/roommates/{a.Id}/invitations", null, accessToken: b.Token),
            HttpStatusCode.Conflict, "ROOMMATE_INVITATION_RECEIVED");
        Assert.Equal(conversationId, received.GetProperty("errors").GetProperty("conversationId")[0].GetString());

        // Hộp thư lời mời của hai bên.
        var inbox = Assert.Single((await Json(await Send(HttpMethod.Get, "/api/roommates/invitations", null, b.Token))).EnumerateArray());
        Assert.Equal((conversationId, a.Id, 100), (inbox.GetProperty("conversationId").GetString(), inbox.GetProperty("user").GetProperty("userId").GetGuid(),
            inbox.GetProperty("user").GetProperty("score").GetInt32()));
        Assert.Equal(conversationId,
            Assert.Single((await Json(await Send(HttpMethod.Get, "/api/roommates/invitations?box=sent", null, a.Token))).EnumerateArray())
                .GetProperty("conversationId").GetString());
        Assert.Empty((await Json(await Send(HttpMethod.Get, "/api/roommates/invitations?box=sent", null, b.Token))).EnumerateArray());
        await AssertError(await Send(HttpMethod.Get, "/api/roommates/invitations?box=spam", null, b.Token), HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        // BR-45: chưa chấp nhận thì không phải cuộc chat.
        Assert.DoesNotContain(await ConversationIds(a), id => id == conversationId);
        await AssertError(await Send(HttpMethod.Get, $"/api/conversations/{conversationId}", null, b.Token), HttpStatusCode.NotFound, "CONVERSATION_NOT_FOUND");
        await AssertError(await Send(HttpMethod.Get, $"/api/conversations/{conversationId}/messages", null, a.Token), HttpStatusCode.NotFound, "CONVERSATION_NOT_FOUND");
        await AssertError(await Post($"/api/conversations/{conversationId}/messages", new { content = "Chào bạn" }, accessToken: a.Token),
            HttpStatusCode.Forbidden, "ROOMMATE_NOT_ACCEPTED");

        // Chỉ người nhận trả lời, chỉ người gửi hủy.
        await AssertError(await Post($"/api/roommates/invitations/{conversationId}/accept", null, accessToken: a.Token), HttpStatusCode.Forbidden, "ROOMMATE_INVITATION_FORBIDDEN");
        await AssertError(await Post($"/api/roommates/invitations/{conversationId}/cancel", null, accessToken: b.Token), HttpStatusCode.Forbidden, "ROOMMATE_INVITATION_FORBIDDEN");
        var outsider = await NewTenant();
        await AssertError(await Post($"/api/roommates/invitations/{conversationId}/accept", null, accessToken: outsider.Token), HttpStatusCode.NotFound, "ROOMMATE_INVITATION_NOT_FOUND");

        var accepted = await Json(await Post($"/api/roommates/invitations/{conversationId}/accept", null, accessToken: b.Token));
        Assert.Equal((conversationId, "Accepted"), (accepted.GetProperty("conversationId").GetString(), accepted.GetProperty("status").GetString()));
        Assert.Equal(1, await CountNotifications(a, "RoommateInvitationAccepted"));
        await AssertError(await Post($"/api/roommates/invitations/{conversationId}/accept", null, accessToken: b.Token), HttpStatusCode.Conflict, "ROOMMATE_INVITATION_NOT_PENDING");

        // Thành chat: lời nhắn là tin đầu tiên của người mời, cả hai đã đọc; gửi tin được.
        Assert.Contains(await ConversationIds(a), id => id == conversationId);
        var chat = await Json(await Send(HttpMethod.Get, $"/api/conversations/{conversationId}", null, b.Token));
        Assert.Equal(("Roommate", 0), (chat.GetProperty("type").GetString(), chat.GetProperty("unreadCount").GetInt32()));
        var first = Assert.Single((await Json(await Send(HttpMethod.Get, $"/api/conversations/{conversationId}/messages", null, b.Token)))
            .GetProperty("items").EnumerateArray());
        Assert.Equal(("Text", "Mình cũng học gần đây, ở ghép nhé?", a.Id),
            (first.GetProperty("type").GetString(), first.GetProperty("content").GetString(), first.GetProperty("senderId").GetGuid()));
        Assert.Equal(HttpStatusCode.Created, (await Post($"/api/conversations/{conversationId}/messages", new { content = "Chào bạn!" }, accessToken: b.Token)).StatusCode);

        await AssertError(await Post($"/api/roommates/{b.Id}/invitations", null, accessToken: a.Token), HttpStatusCode.Conflict, "ROOMMATE_ALREADY_CONNECTED");
        Assert.Empty((await Json(await Send(HttpMethod.Get, "/api/roommates/invitations", null, b.Token))).EnumerateArray());

        // Người nhận phải qua lọc cứng với người gửi; người gửi phải có hồ sơ đang bật.
        var rich = await NewTenant();
        await SaveProfile(rich, Body(area.Wards[..1], budgetMin: 8_000_000, budgetMax: 9_000_000));
        await AssertError(await Post($"/api/roommates/{rich.Id}/invitations", null, accessToken: a.Token), HttpStatusCode.NotFound, "ROOMMATE_PROFILE_NOT_FOUND");
        await AssertError(await Post($"/api/roommates/{a.Id}/invitations", null, accessToken: outsider.Token), HttpStatusCode.Conflict, "ROOMMATE_PROFILE_REQUIRED");
    }

    [Fact]
    public async Task Crossed_invitations_sent_at_the_same_time_leave_one_pending_invitation()
    {
        var area = await NewArea();
        var a = await NewTenant();
        var b = await NewTenant();
        await SaveProfile(a, Body(area.Wards[..1]));
        await SaveProfile(b, Body(area.Wards[..1]));

        var results = await Task.WhenAll(
            Post($"/api/roommates/{b.Id}/invitations", null, accessToken: a.Token),
            Post($"/api/roommates/{a.Id}/invitations", null, accessToken: b.Token));
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.Created);
        await AssertError(results.Single(r => r.StatusCode != HttpStatusCode.Created), HttpStatusCode.Conflict, "ROOMMATE_INVITATION_RECEIVED");
        Assert.Equal(1L, await Api.ScalarAsync<long>("""
            select count(*) from conversations where type = 'Roommate' and request_status = 'Pending'
              and ((user_a_id = @a and user_b_id = @b) or (user_a_id = @b and user_b_id = @a))
            """, ("a", a.Id), ("b", b.Id)));
    }

    [Fact]
    public async Task Senders_keep_at_most_ten_pending_invitations_and_wait_30_days_after_a_decline()
    {
        var area = await NewArea();
        var sender = await NewTenant();
        await SaveProfile(sender, Body(area.Wards[..1]));
        var recipients = new List<Mate>();
        for (var i = 0; i < 11; i++)
        {
            var r = await NewTenant();
            await SaveProfile(r, Body(area.Wards[..1]));
            recipients.Add(r);
        }

        var ids = new List<string>();
        foreach (var r in recipients.Take(10))
        {
            var res = await Post($"/api/roommates/{r.Id}/invitations", null, accessToken: sender.Token);
            Assert.Equal(HttpStatusCode.Created, res.StatusCode);
            ids.Add((await Json(res)).GetProperty("conversationId").GetString()!);
        }
        await AssertError(await Post($"/api/roommates/{recipients[10].Id}/invitations", null, accessToken: sender.Token),
            HttpStatusCode.Conflict, "ROOMMATE_INVITATION_LIMIT");

        // Hủy một lời mời thì gửi được lời mời thứ 11.
        Assert.Equal("Cancelled", (await Json(await Post($"/api/roommates/invitations/{ids[9]}/cancel", null, accessToken: sender.Token)))
            .GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Created, (await Post($"/api/roommates/{recipients[10].Id}/invitations", null, accessToken: sender.Token)).StatusCode);

        // Bị từ chối: 30 ngày sau mới mời lại người đó; người từ chối không bị giới hạn khi mời ngược lại.
        var decliner = recipients[0];
        Assert.Equal("Declined", (await Json(await Post($"/api/roommates/invitations/{ids[0]}/decline", null, accessToken: decliner.Token)))
            .GetProperty("status").GetString());
        Assert.Equal(0, await CountNotifications(sender, "RoommateInvitationAccepted"));
        var tooSoon = await AssertError(await Post($"/api/roommates/{decliner.Id}/invitations", null, accessToken: sender.Token),
            HttpStatusCode.Conflict, "ROOMMATE_REINVITE_TOO_SOON");
        Assert.InRange(tooSoon.GetProperty("retryAfterSeconds").GetInt32(), 29 * 86_400, 30 * 86_400);

        Api.Time.Advance(TimeSpan.FromDays(30) - TimeSpan.FromMinutes(1));
        sender = await Login(sender);
        await AssertError(await Post($"/api/roommates/{decliner.Id}/invitations", null, accessToken: sender.Token),
            HttpStatusCode.Conflict, "ROOMMATE_REINVITE_TOO_SOON");
        Api.Time.Advance(TimeSpan.FromMinutes(1) + TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.Created, (await Post($"/api/roommates/{decliner.Id}/invitations", null, accessToken: sender.Token)).StatusCode);
    }

    [Fact]
    public async Task Pending_invitations_expire_after_seven_days()
    {
        var area = await NewArea();
        var a = await NewTenant();
        var b = await NewTenant();
        var c = await NewTenant();
        foreach (var m in new[] { a, b, c }) await SaveProfile(m, Body(area.Wards[..1]));
        var byJob = (await Json(await Post($"/api/roommates/{b.Id}/invitations", null, accessToken: a.Token))).GetProperty("conversationId").GetGuid();
        var byAccept = (await Json(await Post($"/api/roommates/{b.Id}/invitations", null, accessToken: c.Token))).GetProperty("conversationId").GetGuid();
        Assert.Equal(2, (await Json(await Send(HttpMethod.Get, "/api/roommates/invitations", null, b.Token))).GetArrayLength());

        Api.Time.Advance(TimeSpan.FromDays(7) + TimeSpan.FromSeconds(1));
        (a, b) = (await Login(a), await Login(b));
        // Quá hạn thì không còn trong hộp thư dù job chưa chạy; chấp nhận thì báo hết hạn và chuyển Expired.
        Assert.Equal(0, (await Json(await Send(HttpMethod.Get, "/api/roommates/invitations", null, b.Token))).GetArrayLength());
        await AssertError(await Post($"/api/roommates/invitations/{byAccept}/accept", null, accessToken: b.Token), HttpStatusCode.Conflict, "ROOMMATE_INVITATION_EXPIRED");
        Assert.Equal("Expired", await RequestStatus(byAccept));

        Assert.Equal("Pending", await RequestStatus(byJob));
        Assert.True((await RunJob()).ExpiredInvitations >= 1);
        Assert.Equal("Expired", await RequestStatus(byJob));
        await AssertError(await Post($"/api/roommates/invitations/{byJob}/accept", null, accessToken: b.Token), HttpStatusCode.Conflict, "ROOMMATE_INVITATION_NOT_PENDING");

        // Hết hạn thì mời lại được ngay.
        Assert.Equal(HttpStatusCode.Created, (await Post($"/api/roommates/{b.Id}/invitations", null, accessToken: a.Token)).StatusCode);
    }

    // ----- FR-RM-07, BR-36 -----

    [Fact]
    public async Task Five_reporters_suspend_a_profile_until_staff_dismiss_the_reports()
    {
        var area = await NewArea();
        var owner = await NewTenant();
        await SaveProfile(owner, Body(area.Wards[..1]));
        var viewer = await NewTenant();
        await SaveProfile(viewer, Body(area.Wards[..1]));
        var target = owner.Id.ToString().ToUpperInvariant();

        // Không báo cáo được hồ sơ của mình, hồ sơ không tồn tại, hoặc khi chủ hồ sơ đã chặn mình.
        await AssertError(await Report(owner, target), HttpStatusCode.NotFound, "REPORT_TARGET_NOT_FOUND");
        await AssertError(await Report(viewer, Guid.NewGuid().ToString()), HttpStatusCode.NotFound, "REPORT_TARGET_NOT_FOUND");
        var blocked = await NewTenant();
        await Post($"/api/users/{blocked.Id}/block", null, accessToken: owner.Token);
        await AssertError(await Report(blocked, target), HttpStatusCode.NotFound, "REPORT_TARGET_NOT_FOUND");

        for (var i = 0; i < 5; i++)
        {
            var reporter = await NewTenant();
            var res = await Report(reporter, target);
            Assert.Equal(HttpStatusCode.Created, res.StatusCode);
            Assert.Equal(owner.Id.ToString(), (await Json(res)).GetProperty("targetId").GetString());
            if (i == 0) await AssertError(await Report(reporter, owner.Id.ToString()), HttpStatusCode.Conflict, "REPORT_EXISTS");
            Assert.Equal(i == 4, await IsSuspended(owner));
        }

        await AssertError(await Send(HttpMethod.Get, $"/api/roommates/{owner.Id}", null, viewer.Token), HttpStatusCode.NotFound, "ROOMMATE_PROFILE_NOT_FOUND");
        Assert.DoesNotContain(owner.Id, await SuggestedIds(viewer, ""));
        // Chủ hồ sơ không tự gỡ được.
        Assert.True((await Json(await Send(HttpMethod.Patch, $"{Profile}/active", new { isActive = true }, owner.Token))).GetProperty("isSuspended").GetBoolean());

        var admin = await CreateAdmin();
        var detail = await Json(await Send(HttpMethod.Get, $"/api/admin/reports/RoommateProfile/{owner.Id}", null, admin));
        Assert.Equal(("Test User", true), (detail.GetProperty("target").GetProperty("title").GetString(), detail.GetProperty("target").GetProperty("isHidden").GetBoolean()));
        Assert.Equal(5, detail.GetProperty("reports").GetArrayLength());

        // Bỏ qua báo cáo: hồ sơ hiện lại.
        Assert.Equal(HttpStatusCode.OK, (await Post($"/api/admin/reports/RoommateProfile/{owner.Id}/resolve", new { action = "None" }, accessToken: admin)).StatusCode);
        Assert.False(await IsSuspended(owner));
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, $"/api/roommates/{owner.Id}", null, viewer.Token)).StatusCode);

        // Admin ẩn nội dung: tạm ẩn ngay, cần ghi chú.
        Assert.Equal(HttpStatusCode.Created, (await Report(viewer, target)).StatusCode);
        await AssertError(await Post($"/api/admin/reports/RoommateProfile/{owner.Id}/resolve", new { action = "HideContent" }, accessToken: admin),
            HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        Assert.Equal(HttpStatusCode.OK, (await Post($"/api/admin/reports/RoommateProfile/{owner.Id}/resolve",
            new { action = "HideContent", note = "Ảnh và thông tin giả" }, accessToken: admin)).StatusCode);
        Assert.True(await IsSuspended(owner));
        Assert.Equal(1L, await Api.ScalarAsync<long>(
            "select count(*) from audit_logs where action = 'SuspendRoommateProfile' and target_id = @id", ("id", owner.Id.ToString())));
    }

    // ----- BR-41, FR-RM-08 -----

    [Fact]
    public async Task Profiles_get_one_reminder_after_57_days_and_turn_off_after_60_days()
    {
        var area = await NewArea();
        var me = await NewTenant();
        await SaveProfile(me, Body(area.Wards[..1]));

        Api.Time.Advance(TimeSpan.FromDays(57) - TimeSpan.FromMinutes(1));
        await RunJob();
        Assert.Equal(0, await CountNotifications(me, "RoommateProfileExpiring"));

        Api.Time.Advance(TimeSpan.FromMinutes(1));
        await RunJob();
        await RunJob();
        Assert.Equal(1, await CountNotifications(me, "RoommateProfileExpiring"));
        me = await Login(me);
        Assert.True((await Json(await Send(HttpMethod.Get, Profile, null, me.Token))).GetProperty("isActive").GetBoolean());

        Api.Time.Advance(TimeSpan.FromDays(3));
        await RunJob();
        await RunJob();
        me = await Login(me);
        var mine = await Json(await Send(HttpMethod.Get, Profile, null, me.Token));
        Assert.False(mine.GetProperty("isActive").GetBoolean());
        Assert.NotEqual(JsonValueKind.Null, mine.GetProperty("deactivatedAt").ValueKind);
        Assert.Equal(1, await CountNotifications(me, "RoommateProfileDeactivated"));
        Assert.Equal(1, await CountNotifications(me, "RoommateProfileExpiring"));
    }

    [Fact]
    public async Task New_matching_profiles_are_announced_once_a_day_and_never_twice()
    {
        // 20:00 giờ Việt Nam (13:00 UTC) để bước sau sang ngày mới mà hồ sơ mới vẫn trong cửa sổ 24 giờ.
        var now = Api.Time.GetUtcNow().UtcDateTime;
        var evening = now.AddHours(7).Date.AddHours(13);
        if (evening <= now) evening = evening.AddDays(1);
        Api.Time.Advance(evening - now);

        var area = await NewArea();
        var me = await NewTenant();
        await SaveProfile(me, Body(area.Wards[..1]));
        var perfect = await NewTenant();
        await SaveProfile(perfect, Body(area.Wards[..1]));
        var close = await NewTenant();
        await SaveProfile(close, Body(area.Wards[..1], sleep: "Early"));
        var weak = await NewTenant();       // 100 - 10 (giờ ngủ) - 10 (sạch sẽ) - 15 (hút thuốc) = 65: không báo
        await SaveProfile(weak, Body(area.Wards[..1], sleep: "Late", cleanliness: 5, smokes: true));
        var iHid = await NewTenant();       // tôi đã ẩn người này: không báo cho tôi
        await SaveProfile(iHid, Body(area.Wards[..1]));
        Assert.Equal(HttpStatusCode.OK, (await Post($"/api/roommates/{iHid.Id}/hide", null, accessToken: me.Token)).StatusCode);
        var noMatch = await NewTenant();
        await SaveProfile(noMatch, Body(area.Wards[..1], budgetMin: 8_000_000, budgetMax: 9_000_000));

        await RunJob();
        Assert.Equal(1, await CountNotifications(me, "RoommateMatch"));
        // perfect (100), close (90); weak dưới 80, iHid đã bị ẩn, noMatch không qua lọc cứng.
        Assert.Equal(("2", perfect.Id.ToString()), await LastMatch(me));
        // Người nhận khác cũng được báo; hồ sơ không hợp ai thì không có thông báo.
        Assert.Equal(1, await CountNotifications(perfect, "RoommateMatch"));
        Assert.Equal(0, await CountNotifications(noMatch, "RoommateMatch"));

        // Hồ sơ mới thêm trong cùng ngày: không báo thêm (tối đa một lần mỗi ngày).
        Api.Time.Advance(TimeSpan.FromMinutes(10));
        var later = await NewTenant();
        await SaveProfile(later, Body(area.Wards[..1], noise: 4));
        await RunJob();
        Assert.Equal(1, await CountNotifications(me, "RoommateMatch"));

        // Sang ngày mới (01:10): chỉ báo hồ sơ chưa từng báo, không báo lại perfect, close dù vẫn trong cửa sổ 24 giờ.
        Api.Time.Advance(TimeSpan.FromHours(5));
        await RunJob();
        await RunJob();
        Assert.Equal(2, await CountNotifications(me, "RoommateMatch"));
        Assert.Equal(("1", later.Id.ToString()), await LastMatch(me));
        Assert.Equal("1 new roommate profile matches you 80% or more.",
            await Api.ScalarAsync<string>("select body from notifications where user_id = @u and type = 'RoommateMatch' order by created_at desc limit 1",
                ("u", me.Id)));
    }

    // ----- Hỗ trợ -----

    private sealed record Mate(string Token, Guid Id, string Email, string Phone);

    private sealed record Area(string Province, int[] Wards, Guid Campus);

    /// <summary>Người thuê có ảnh đại diện, giới tính, ngày sinh và số điện thoại (để kiểm tra không bị lộ).</summary>
    private async Task<Mate> NewTenant(string? gender = "Male", bool avatar = true)
    {
        var email = NewEmail();
        var token = AccessOf(await CreateVerifiedAccount(email));
        var phone = "+849" + Random.Shared.Next(0, 100_000_000).ToString("D8");
        await Api.ExecuteAsync("update users set gender = @g, avatar_url = @a, date_of_birth = @d, phone = @p where email = @e",
            ("g", gender), ("a", avatar ? "https://res.cloudinary.com/demo/image/upload/avatar.jpg" : null), ("d", BirthDate), ("p", phone), ("e", email));
        return new Mate(token, await Api.ScalarAsync<Guid>("select id from users where email = @e", ("e", email)), email, phone);
    }

    /// <summary>Đăng nhập lại sau khi tua đồng hồ (access token 15 phút kiểm tra theo cùng FakeTimeProvider).</summary>
    private async Task<Mate> Login(Mate m)
    {
        var res = await Post("/api/auth/login", new { account = m.Email, password = GoodPassword });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return m with { Token = AccessOf(await Json(res)) };
    }

    /// <summary>Một tỉnh riêng có 3 xã/phường và một cơ sở trường.</summary>
    private async Task<Area> NewArea()
    {
        var n = Interlocked.Increment(ref _areas);
        var province = $"RM{n:D4}";
        var wards = Enumerable.Range(1, 3).Select(i => 2_000_000 + n * 10 + i).ToArray();
        for (var i = 0; i < wards.Length; i++)
            await Api.ExecuteAsync("""
                insert into wards (id, code, name, kind, province_code, province_name, province_kind)
                values (@w, @c, @name, 'Ward', @p, 'Tỉnh Ở Ghép ' || @p, 'Province')
                """, ("w", wards[i]), ("c", "M" + wards[i]), ("name", $"Phường Thử {i + 1}"), ("p", province));
        var campus = await Api.ScalarAsync<Guid>("""
            insert into campuses (school_name, school_short_name, name, address, ward_id, location)
            values ('Trường Đại học Thử', 'TDT', 'Cơ sở chính', '1 Đường Thử', @w, ST_SetSRID(ST_MakePoint(106.66, 10.77), 4326)::geography)
            returning id
            """, ("w", wards[0]));
        return new Area(province, wards, campus);
    }

    private DateOnly Today() => DateOnly.FromDateTime(Api.Time.GetUtcNow().UtcDateTime.AddHours(7));

    private int ExpectedAge()
    {
        var today = Today();
        var age = today.Year - BirthDate.Year;
        return BirthDate > today.AddYears(-age) ? age - 1 : age;
    }

    /// <summary>Hồ sơ mẫu: hai hồ sơ mặc định giống nhau thì được 100 điểm.</summary>
    private object Body(int[] wards, Guid? campusId = null, long budgetMin = 2_000_000, long budgetMax = 3_000_000, string preferredGender = "Any",
        string sleep = "Normal", int cleanliness = 3, int noise = 3, bool smokes = false, string guests = "Sometimes", int moveInDays = 30,
        string? bio = null, Guid? roomId = null, Guid? tenancyId = null) => new
    {
        campusId, preferredWardIds = wards, budgetMin, budgetMax, moveInDate = Today().AddDays(moveInDays).ToString("yyyy-MM-dd"),
        preferredGender, sleepSchedule = sleep, cleanliness, noiseTolerance = noise, smokes, hasPet = false, acceptsPet = true,
        guestFrequency = guests, bio, roomId, tenancyId,
    };

    private async Task<JsonElement> SaveProfile(Mate m, object body, HttpStatusCode expected = HttpStatusCode.Created)
    {
        var res = await Send(HttpMethod.Put, Profile, body, m.Token);
        Assert.True(res.StatusCode == expected, $"Expected {(int)expected}, got {(int)res.StatusCode}: {await res.Content.ReadAsStringAsync()}");
        return await Json(res);
    }

    private async Task<List<Guid>> SuggestedIds(Mate viewer, string query) =>
        (await Json(await Send(HttpMethod.Get, Suggestions + query, null, viewer.Token))).GetProperty("items").EnumerateArray()
        .Select(i => i.GetProperty("userId").GetGuid()).ToList();

    private async Task<List<string?>> ConversationIds(Mate m) =>
        (await Json(await Send(HttpMethod.Get, "/api/conversations", null, m.Token))).EnumerateArray().Select(c => c.GetProperty("id").GetString()).ToList();

    private Task<HttpResponseMessage> Report(Mate reporter, string targetId) =>
        Post("/api/reports", new { targetType = "RoommateProfile", targetId, reason = "FakeOrScam" }, accessToken: reporter.Token);

    private async Task<bool> IsSuspended(Mate m) =>
        await Api.ScalarAsync<bool>("select suspended_at is not null from roommate_profiles where user_id = @u", ("u", m.Id));

    private Task<string?> RequestStatus(Guid conversationId) =>
        Api.ScalarAsync<string>("select request_status from conversations where id = @id", ("id", conversationId));

    private async Task<int> CountNotifications(Mate m, string type) =>
        (int)await Api.ScalarAsync<long>("select count(*) from notifications where user_id = @u and type = @t", ("u", m.Id), ("t", type));

    private async Task<(string? Count, string? UserId)> LastMatch(Mate m) => (
        await Api.ScalarAsync<string>("select data->>'count' from notifications where user_id = @u and type = 'RoommateMatch' order by created_at desc limit 1", ("u", m.Id)),
        await Api.ScalarAsync<string>("select data->>'userId' from notifications where user_id = @u and type = 'RoommateMatch' order by created_at desc limit 1", ("u", m.Id)));

    private Task<RoommateJobResult> RunJob() =>
        Api.Services.GetRequiredService<RoommateJob>().RunOnceAsync(CancellationToken.None);

    private static (decimal Points, int Max, string? Mine, string? Theirs, bool Same) Line(JsonElement l) => (
        l.GetProperty("points").GetDecimal(), l.GetProperty("maxPoints").GetInt32(), l.GetProperty("myValue").GetString(),
        l.GetProperty("theirValue").GetString(), l.GetProperty("isSame").GetBoolean());

    /// <summary>BR-45: không có số điện thoại, email, ngày sinh trong JSON thô.</summary>
    private static void AssertNoPrivateFields(string raw, params Mate[] people)
    {
        foreach (var name in new[] { "\"phone\"", "\"email\"", "\"dateOfBirth\"" })
            Assert.DoesNotContain(name, raw, StringComparison.OrdinalIgnoreCase);
        foreach (var p in people)
        {
            Assert.DoesNotContain(p.Email, raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(p.Phone, raw);
            Assert.DoesNotContain(BirthDate.ToString("yyyy-MM-dd"), raw);
        }
    }
}
