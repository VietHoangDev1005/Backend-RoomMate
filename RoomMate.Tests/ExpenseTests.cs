using System.Net;
using System.Text.Json;
using RoomMate.Tests.Infrastructure;

namespace RoomMate.Tests;

/// <summary>FR-SPL-01 đến FR-SPL-07, BR-60 đến BR-67 qua API.</summary>
public sealed class ExpenseTests(ApiFactory api) : ApiTestBase(api)
{
    [Fact]
    public async Task Expenses_split_balances_and_suggested_transfers_add_up()
    {
        var s = await SelfManagedRoom();

        // BR-60, BR-61: kiểm tra đầu vào.
        await AssertError(await AddExpense(s.A, s, 500, "Equal", [s.MemberA]), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        await AssertError(await AddExpense(s.A, s, 300_000, "Equal", [s.MemberA], category: "Invoice"), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        await AssertError(await AddExpense(s.A, s, 300_000, "Equal", [Guid.NewGuid().ToString()]), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        await AssertError(await Post($"/api/tenancies/{s.Id}/expenses", Body(s, 300_000, "Percentage",
            [new { memberId = s.MemberA, value = 50 }, new { memberId = s.MemberB, value = 40 }]), accessToken: s.A), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        var (outsider, _) = await Tenant();
        await AssertError(await AddExpense(outsider, s, 300_000, "Equal", [s.MemberA]), HttpStatusCode.NotFound, "TENANCY_NOT_FOUND");

        // 100.000 đ chia đều 3 người, A trả: 33.000 mỗi người, phần lẻ 1.000 đ vào A (BR-62).
        var small = await Json(await AddExpense(s.A, s, 100_000, "Equal", [s.MemberA, s.MemberB, s.MemberC]));
        Assert.Equal(34_000L, ShareOf(small, s.MemberA));
        Assert.Equal(33_000L, ShareOf(small, s.MemberC));
        Assert.Equal(100_000L, small.GetProperty("shares").EnumerateArray().Sum(x => x.GetProperty("amount").GetInt64()));

        // 300.000 đ chia đều: B và C mỗi người nợ A 100.000 đ (C là thành viên tạm, vẫn chia được).
        var groceries = await Json(await AddExpense(s.A, s, 300_000, "Equal", [s.MemberA, s.MemberB, s.MemberC]));
        Assert.Equal(2L, await CountNotifications(s.EmailB, "ExpenseAdded"));
        var b = await Balances(s.A, s);
        Assert.Equal(66_000 + 200_000L, b.GetProperty("myBalance").GetInt64());
        Assert.Equal(-133_000L, BalanceOf(b, s.MemberB));
        Assert.Equal(-133_000L, BalanceOf(b, s.MemberC));
        Assert.Equal(0L, b.GetProperty("members").EnumerateArray().Sum(m => m.GetProperty("balance").GetInt64()));
        var suggestions = b.GetProperty("suggestions").EnumerateArray().Select(t =>
            (t.GetProperty("from").GetProperty("memberId").GetString(), t.GetProperty("to").GetProperty("memberId").GetString(), t.GetProperty("amount").GetInt64())).ToList();
        Assert.Equal([(s.MemberB, s.MemberA, 133_000L), (s.MemberC, s.MemberA, 133_000L)], suggestions);

        // BR-66: chỉ người tạo sửa; đổi sang chia theo số ngày ở (SRS: 30, 30, 15 ngày) và lưu lịch sử.
        var id = groceries.GetProperty("id").GetString();
        await AssertError(await Send(HttpMethod.Put, $"/api/expenses/{id}", Body(s, 300_000, "Equal", Ids(s.MemberB)), s.B), HttpStatusCode.Forbidden, "NOT_EXPENSE_CREATOR");
        var byDays = await Json(await Send(HttpMethod.Put, $"/api/expenses/{id}", Body(s, 3_000_000, "ByDays",
            [new { memberId = s.MemberA, value = 30 }, new { memberId = s.MemberB, value = 30 }, new { memberId = s.MemberC, value = 15 }]), s.A));
        Assert.Equal((1_200_000L, 1_200_000L, 600_000L), (ShareOf(byDays, s.MemberA), ShareOf(byDays, s.MemberB), ShareOf(byDays, s.MemberC)));
        Assert.Equal(1L, await CountNotifications(s.EmailB, "ExpenseUpdated"));
        var history = (await Json(await Send(HttpMethod.Get, $"/api/expenses/{id}/history", null, s.B))).EnumerateArray().ToList();
        var change = Assert.Single(history);
        Assert.Equal(("UpdateExpense", 300_000L, 3_000_000L), (change.GetProperty("action").GetString(),
            change.GetProperty("oldData").GetProperty("amount").GetInt64(), change.GetProperty("newData").GetProperty("amount").GetInt64()));

        // Xóa chi tiêu nhỏ thì số dư chỉ còn của chi tiêu lớn.
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Delete, $"/api/expenses/{small.GetProperty("id").GetString()}", null, s.A)).StatusCode);
        b = await Balances(s.B, s);
        Assert.Equal((1_800_000L, -1_200_000L, -600_000L), (BalanceOf(b, s.MemberA), b.GetProperty("myBalance").GetInt64(), BalanceOf(b, s.MemberC)));

        // FR-SPL-07: thống kê.
        var stats = await Json(await Send(HttpMethod.Get, $"/api/tenancies/{s.Id}/expenses/stats", null, s.B));
        Assert.Equal((3_000_000L, 1_200_000L), (stats.GetProperty("total").GetInt64(), stats.GetProperty("myShare").GetInt64()));
        Assert.Equal(3_000_000L, Assert.Single(stats.GetProperty("byCategory").EnumerateArray()).GetProperty("amount").GetInt64());
        Assert.Equal(3_000_000L, stats.GetProperty("byMonth").EnumerateArray().Single(m => m.GetProperty("key").GetString() == Today().ToString("yyyy-MM"))
            .GetProperty("amount").GetInt64());
    }

    [Fact]
    public async Task Payments_count_only_after_the_receiver_confirms()
    {
        var s = await SelfManagedRoom();
        await AddExpense(s.A, s, 300_000, "Equal", [s.MemberA, s.MemberB, s.MemberC]);

        // BR-65: ghi nhận trả nợ chờ người nhận xác nhận; chưa xác nhận thì số dư chưa đổi.
        await AssertError(await Post($"/api/tenancies/{s.Id}/settlements", new { toMemberId = s.MemberB, amount = 1000 }, accessToken: s.B),
            HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        var pending = await Json(await Post($"/api/tenancies/{s.Id}/settlements", new { toMemberId = s.MemberA, amount = 100_000 }, accessToken: s.B));
        var pid = pending.GetProperty("id").GetString();
        Assert.Equal(("Settlement", "Pending"), (pending.GetProperty("kind").GetString(), pending.GetProperty("status").GetString()));
        Assert.Equal(1L, await CountNotifications(s.EmailA, "SettlementRecorded"));
        Assert.Equal(-100_000L, BalanceOf(await Balances(s.A, s), s.MemberB));
        await AssertError(await Post($"/api/settlements/{pid}/confirm", null, accessToken: s.B), HttpStatusCode.Forbidden, "NOT_SETTLEMENT_RECEIVER");
        await AssertError(await Send(HttpMethod.Put, $"/api/expenses/{pid}", Body(s, 1_000, "Equal", Ids(s.MemberA)), s.B), HttpStatusCode.Conflict, "SETTLEMENT_NOT_EDITABLE");

        // Nhắc xác nhận: chưa đủ 7 ngày thì chưa nhắc được; đủ thì nhắc, mỗi ngày một lần.
        await AssertError(await Post($"/api/settlements/{pid}/remind", null, accessToken: s.B), HttpStatusCode.Conflict, "REMINDER_TOO_EARLY");
        await Api.ExecuteAsync("update shared_expenses set created_at = created_at - interval '8 days' where id = @id", ("id", Guid.Parse(pid!)));
        Assert.Equal(HttpStatusCode.OK, (await Post($"/api/settlements/{pid}/remind", null, accessToken: s.B)).StatusCode);
        Assert.Equal(1L, await CountNotifications(s.EmailA, "SettlementReminder"));
        await AssertError(await Post($"/api/settlements/{pid}/remind", null, accessToken: s.B), HttpStatusCode.Conflict, "REMINDER_TOO_SOON");

        var confirmed = await Json(await Post($"/api/settlements/{pid}/confirm", null, accessToken: s.A));
        Assert.Equal("Confirmed", confirmed.GetProperty("status").GetString());
        Assert.Equal(0L, BalanceOf(await Balances(s.A, s), s.MemberB));
        Assert.Equal(1L, await CountNotifications(s.EmailB, "SettlementConfirmed"));
        await AssertError(await Send(HttpMethod.Delete, $"/api/expenses/{pid}", null, s.B), HttpStatusCode.Conflict, "SETTLEMENT_CONFIRMED");

        // Từ chối: số dư không đổi, người trả xóa được khoản đã bị từ chối.
        var wrong = (await Json(await Post($"/api/tenancies/{s.Id}/settlements", new { toMemberId = s.MemberA, amount = 50_000 }, accessToken: s.B))).GetProperty("id").GetString();
        Assert.Equal("Rejected", (await Json(await Post($"/api/settlements/{wrong}/reject", null, accessToken: s.A))).GetProperty("status").GetString());
        Assert.Equal(0L, BalanceOf(await Balances(s.A, s), s.MemberB));
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Delete, $"/api/expenses/{wrong}", null, s.B)).StatusCode);

        // Người nhận chưa có tài khoản (C): người đại diện A xác nhận thay.
        var toC = (await Json(await Post($"/api/tenancies/{s.Id}/settlements", new { toMemberId = s.MemberC, amount = 10_000 }, accessToken: s.B))).GetProperty("id").GetString();
        await Post($"/api/settlements/{toC}/confirm", null, accessToken: s.A);
        var after = await Balances(s.B, s);
        Assert.Equal((10_000L, -110_000L), (after.GetProperty("myBalance").GetInt64(), BalanceOf(after, s.MemberC)));

        // Nhắc nợ: chỉ người được nợ nhắc người đang nợ có tài khoản.
        await AssertError(await Post($"/api/tenancies/{s.Id}/balances/remind", new { memberId = s.MemberC }, accessToken: s.A), HttpStatusCode.Conflict, "MEMBER_HAS_NO_ACCOUNT");
        await AssertError(await Post($"/api/tenancies/{s.Id}/balances/remind", new { memberId = s.MemberA }, accessToken: s.B), HttpStatusCode.Conflict, "NOTHING_OWED");
    }

    [Fact]
    public async Task Members_leave_only_when_settled_unless_the_representative_allows_it()
    {
        var s = await SelfManagedRoom();
        await AddExpense(s.A, s, 200_000, "Equal", [s.MemberA, s.MemberB]);

        // BR-67: B còn nợ 100.000 đ.
        await AssertError(await Post($"/api/tenancies/{s.Id}/members/{s.MemberB}/leave", new { }, accessToken: s.B), HttpStatusCode.Conflict, "BALANCE_NOT_SETTLED");
        await AssertError(await Post($"/api/tenancies/{s.Id}/members/{s.MemberB}/leave", new { allowUnsettledBalance = true }, accessToken: s.B),
            HttpStatusCode.Conflict, "BALANCE_NOT_SETTLED");
        Assert.Equal(HttpStatusCode.OK, (await Post($"/api/tenancies/{s.Id}/members/{s.MemberB}/leave", new { allowUnsettledBalance = true }, accessToken: s.A)).StatusCode);

        // Đã rời vẫn xem số dư và trả nợ được; kết thúc lượt thuê không xóa dữ liệu chia tiền.
        Assert.Equal(-100_000L, (await Balances(s.B, s)).GetProperty("myBalance").GetInt64());
        Assert.Equal(HttpStatusCode.Created, (await Post($"/api/tenancies/{s.Id}/settlements", new { toMemberId = s.MemberA, amount = 100_000 }, accessToken: s.B)).StatusCode);
        await AssertError(await AddExpense(s.B, s, 50_000, "Equal", [s.MemberA]), HttpStatusCode.Forbidden, "NOT_CURRENT_MEMBER");
    }

    [Fact]
    public async Task Room_invoices_are_split_once_and_cancelling_the_invoice_cancels_the_split()
    {
        var r = await RoomTenancy();

        // Hóa đơn nháp chưa chia được.
        var draft = (await Json(await Post($"/api/tenancies/{r.Id}/invoices", new { period = Today().ToString("yyyy-MM") }, accessToken: r.Landlord))).GetProperty("id").GetString();
        await AssertError(await Post($"/api/invoices/{draft}/split", new { }, accessToken: r.T1), HttpStatusCode.Conflict, "INVOICE_NOT_SENT");
        await Post($"/api/invoices/{draft}/send", null, accessToken: r.Landlord);
        var total = (await Json(await Send(HttpMethod.Get, $"/api/invoices/{draft}", null, r.T1))).GetProperty("totalAmount").GetInt64();

        // Chưa ai trả chủ trọ: phải chọn người trả. Mặc định chia đều cho người đang ở tại ngày chốt (BR-63).
        await AssertError(await Post($"/api/invoices/{draft}/split", new { }, accessToken: r.T2), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        var split = await Json(await Post($"/api/invoices/{draft}/split", new { paidByMemberId = r.Member1 }, accessToken: r.T2));
        Assert.Equal(("Invoice", total, "Equal"), (split.GetProperty("category").GetString(), split.GetProperty("amount").GetInt64(), split.GetProperty("splitType").GetString()));
        Assert.Equal(2, split.GetProperty("shares").GetArrayLength());
        Assert.Equal(total, split.GetProperty("shares").EnumerateArray().Sum(x => x.GetProperty("amount").GetInt64()));
        await AssertError(await Post($"/api/invoices/{draft}/split", new { paidByMemberId = r.Member1 }, accessToken: r.T1), HttpStatusCode.Conflict, "INVOICE_ALREADY_SPLIT");

        // Chi tiêu gắn hóa đơn chỉ đổi cách chia, không xóa được.
        var id = split.GetProperty("id").GetString();
        await AssertError(await Send(HttpMethod.Delete, $"/api/expenses/{id}", null, r.T2), HttpStatusCode.Conflict, "INVOICE_EXPENSE_LOCKED");
        var exact = await Json(await Send(HttpMethod.Put, $"/api/expenses/{id}", new
        {
            amount = 1, title = "Đổi tên", splitType = "Exact",
            participants = new object[] { new { memberId = r.Member1, value = total - 1_000_000 }, new { memberId = r.Member2, value = 1_000_000 } },
        }, r.T2));
        Assert.Equal((total, "Invoice " + Today().ToString("MM/yyyy"), 1_000_000L), (exact.GetProperty("amount").GetInt64(), exact.GetProperty("title").GetString(), ShareOf(exact, r.Member2)));

        // BR-63: hủy hóa đơn thì khoản chia cũng bị hủy, số dư về 0.
        Assert.Equal(HttpStatusCode.OK, (await Post($"/api/invoices/{draft}/cancel", null, accessToken: r.Landlord)).StatusCode);
        await AssertError(await Send(HttpMethod.Get, $"/api/expenses/{id}", null, r.T1), HttpStatusCode.NotFound, "EXPENSE_NOT_FOUND");
        Assert.Equal(0L, (await Balances(r.T1, r.Id)).GetProperty("myBalance").GetInt64());
        Assert.Contains(await Api.ScalarAsync<string>("select reason from audit_logs where target_id = @id and action = 'DeleteExpense'", ("id", id!)), "Invoice cancelled");
    }

    // ---------- Helpers ----------

    private sealed record Room(string Id, string A, string B, string EmailA, string EmailB, string MemberA, string MemberB, string MemberC);

    private sealed record RoomScene(string Id, string Landlord, string T1, string T2, string Member1, string Member2);

    private DateOnly Today() => DateOnly.FromDateTime(Api.Time.GetUtcNow().UtcDateTime.AddHours(7));

    /// <summary>Phòng tự quản: A (người đại diện), B (vào bằng mã), C (thành viên tạm).</summary>
    private async Task<Room> SelfManagedRoom()
    {
        var (a, emailA) = await Tenant();
        var (b, emailB) = await Tenant();
        var t = await Json(await Post("/api/tenancies", new
        {
            displayName = "Phòng 7", startDate = Today().AddDays(-10).ToString("yyyy-MM-dd"), monthlyRent = 3_000_000, billingDay = 1,
        }, accessToken: a));
        var id = t.GetProperty("id").GetString()!;
        await Post("/api/tenancies/join", new { code = t.GetProperty("inviteCode").GetString() }, accessToken: b);
        var members = (await Json(await Post($"/api/tenancies/{id}/members", new { fullName = "Cường" }, accessToken: a))).GetProperty("members").EnumerateArray().ToList();
        string IdOf(Func<JsonElement, bool> match) => members.Single(match).GetProperty("id").GetString()!;
        var meA = (await Json(await Send(HttpMethod.Get, "/api/users/me/tenancy", null, a))).GetProperty("myMemberId").GetString()!;
        var meB = (await Json(await Send(HttpMethod.Get, "/api/users/me/tenancy", null, b))).GetProperty("myMemberId").GetString()!;
        return new Room(id, a, b, emailA, emailB, meA, meB, IdOf(m => m.GetProperty("displayName").GetString() == "Cường"));
    }

    /// <summary>Phòng có chủ trọ, hai người thuê ở từ đầu tháng trước, chỉ số kỳ này đã xác nhận, chủ trọ có tài khoản nhận tiền.</summary>
    private async Task<RoomScene> RoomTenancy()
    {
        var (wardId, _) = await CreateWard();
        var landlordEmail = NewEmail();
        var landlord = AccessOf(await CreateVerifiedAccount(landlordEmail, NewPhone(), "Landlord"));
        var room = await CreateRoom(landlord, await CreateProperty(landlord, wardId));
        await Approve(room);
        await Api.ExecuteAsync("""
            update users set bank_bin = '970436', bank_name = 'Vietcombank', bank_account_number = '0123456789', bank_account_name = 'NGUYEN VAN A'
            where email = @e
            """, ("e", landlordEmail));
        var (t1, e1) = await Tenant();
        var (t2, e2) = await Tenant();
        var start = new DateOnly(Today().Year, Today().Month, 1).AddMonths(-1);
        var t = await Json(await Post($"/api/landlord/rooms/{room}/tenancy", new
        {
            startDate = start.ToString("yyyy-MM-dd"), billingDay = 1, electricityReading = 100,
            members = new[] { new { fullName = "Lan", email = e1 }, new { fullName = "Minh", email = e2 } },
        }, accessToken: landlord));
        var id = t.GetProperty("id").GetString()!;
        foreach (var token in new[] { t1, t2 })
        {
            var invitation = Assert.Single((await Json(await Send(HttpMethod.Get, "/api/users/me/tenancy-invitations", null, token))).EnumerateArray());
            await Post($"/api/tenancy-invitations/{invitation.GetProperty("memberId").GetString()}/accept", null, accessToken: token);
        }
        await Post($"/api/tenancies/{id}/meter-readings", new { period = Today().ToString("yyyy-MM"), electricityReading = 180 }, accessToken: landlord);
        var m1 = (await Json(await Send(HttpMethod.Get, "/api/users/me/tenancy", null, t1))).GetProperty("myMemberId").GetString()!;
        var m2 = (await Json(await Send(HttpMethod.Get, "/api/users/me/tenancy", null, t2))).GetProperty("myMemberId").GetString()!;
        return new RoomScene(id, landlord, t1, t2, m1, m2);
    }

    private async Task<(string Token, string Email)> Tenant()
    {
        var email = NewEmail();
        return (AccessOf(await CreateVerifiedAccount(email)), email);
    }

    private static object[] Ids(params string[] memberIds) => memberIds.Select(m => (object)new { memberId = m }).ToArray();

    private static object Body(Room s, long amount, string splitType, object[] participants, string category = "Groceries") => new
    {
        title = "Đi chợ", amount, paidByMemberId = s.MemberA, category, splitType, participants,
    };

    private Task<HttpResponseMessage> AddExpense(string token, Room s, long amount, string splitType, string[] members, string category = "Groceries") =>
        Post($"/api/tenancies/{s.Id}/expenses", Body(s, amount, splitType, Ids(members), category), accessToken: token);

    private async Task<JsonElement> Balances(string token, Room s) => await Balances(token, s.Id);

    private async Task<JsonElement> Balances(string token, string tenancyId) =>
        await Json(await Send(HttpMethod.Get, $"/api/tenancies/{tenancyId}/balances", null, token));

    private static long ShareOf(JsonElement expense, string memberId) =>
        expense.GetProperty("shares").EnumerateArray().Single(x => x.GetProperty("member").GetProperty("memberId").GetString() == memberId).GetProperty("amount").GetInt64();

    private static long BalanceOf(JsonElement balances, string memberId) =>
        balances.GetProperty("members").EnumerateArray().Single(x => x.GetProperty("member").GetProperty("memberId").GetString() == memberId).GetProperty("balance").GetInt64();

    private Task<long> CountNotifications(string email, string type) => Api.ScalarAsync<long>(
        "select count(*) from notifications n join users u on u.id = n.user_id where u.email = @e and n.type = @t", ("e", email), ("t", type));
}
