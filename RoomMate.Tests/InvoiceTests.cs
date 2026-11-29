using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RoomMate.Presentation.BackgroundServices;
using RoomMate.Tests.Infrastructure;

namespace RoomMate.Tests;

/// <summary>FR-INV-01 đến FR-INV-09, BR-52 đến BR-59.</summary>
public sealed class InvoiceTests(ApiFactory api) : ApiTestBase(api)
{
    [Fact]
    public async Task Room_invoice_goes_from_readings_to_draft_send_and_payment()
    {
        var s = await Setup();

        // FR-INV-01: người đại diện gửi chỉ số kèm ảnh, chờ chủ trọ xác nhận.
        await AssertError(await Reading(s.Tenant, s.Tenancy, Current, 250), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        var pending = await Json(await Reading(s.Tenant, s.Tenancy, Current, 250, photo: "https://res.cloudinary.com/x/meter.jpg"));
        Assert.Equal(("PendingConfirmation", 150), (pending.GetProperty("status").GetString(), pending.GetProperty("electricityUsage").GetInt32()));
        Assert.Equal(1L, await CountNotifications(s.LandlordEmail, "MeterReadingSubmitted"));
        await AssertError(await CreateInvoice(s.Landlord, s.Tenancy, Current), HttpStatusCode.Conflict, "READING_REQUIRED");
        Assert.Equal(HttpStatusCode.OK, (await Post($"/api/tenancies/{s.Tenancy}/meter-readings/{pending.GetProperty("id").GetString()}/confirm", null,
            accessToken: s.Landlord)).StatusCode);

        // FR-INV-02: chỉ chủ trọ lập; dòng theo bảng 12.6a: tiền phòng + điện (150 kWh × 3.500) + nước theo người (1 × 100.000)
        // + internet theo phòng 100.000 + rác theo phòng 20.000 (gửi xe 0 đ thì không có dòng).
        await AssertError(await CreateInvoice(s.Tenant, s.Tenancy, Current), HttpStatusCode.Forbidden, "NOT_TENANCY_MANAGER");
        var draft = await Json(await CreateInvoice(s.Landlord, s.Tenancy, Current));
        var id = draft.GetProperty("id").GetString();
        Assert.Equal(("Draft", 2_500_000 + 525_000 + 100_000 + 100_000 + 20_000L), (draft.GetProperty("status").GetString(), draft.GetProperty("totalAmount").GetInt64()));
        var electricity = draft.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("type").GetString() == "Electricity");
        Assert.Equal((100, 250, 3500L), (electricity.GetProperty("previousReading").GetInt32(), electricity.GetProperty("currentReading").GetInt32(),
            electricity.GetProperty("unitPrice").GetInt64()));
        await AssertError(await CreateInvoice(s.Landlord, s.Tenancy, Current), HttpStatusCode.Conflict, "INVOICE_EXISTS");
        await AssertError(await Reading(s.Landlord, s.Tenancy, Current, 260), HttpStatusCode.Conflict, "INVOICE_EXISTS");

        // Người thuê không thấy bản nháp.
        await AssertError(await Send(HttpMethod.Get, $"/api/invoices/{id}", null, s.Tenant), HttpStatusCode.NotFound, "INVOICE_NOT_FOUND");
        Assert.Empty((await Json(await Send(HttpMethod.Get, $"/api/tenancies/{s.Tenancy}/invoices", null, s.Tenant))).EnumerateArray());

        // FR-INV-03: sửa tiền phòng, thêm phát sinh và giảm trừ (giảm trừ lưu số âm).
        var edited = await Json(await Send(HttpMethod.Put, $"/api/invoices/{id}", new
        {
            rentAmount = 2_400_000, note = "Giảm do sửa máy lạnh",
            items = new object[] { new { type = "Other", description = "Thay vòi nước", amount = 50_000 }, new { type = "Discount", description = "Máy lạnh hỏng 3 ngày", amount = 25_000 } },
        }, s.Landlord));
        Assert.Equal(2_400_000 + 525_000 + 100_000 + 100_000 + 20_000 + 50_000 - 25_000L, edited.GetProperty("totalAmount").GetInt64());
        Assert.Equal(-25_000L, edited.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("type").GetString() == "Discount").GetProperty("amount").GetInt64());
        await AssertError(await Send(HttpMethod.Put, $"/api/invoices/{id}", new { items = new object[] { new { type = "Discount", description = "Quá nhiều", amount = 9_000_000 } } }, s.Landlord),
            HttpStatusCode.BadRequest, "INVOICE_TOTAL_NEGATIVE");
        await AssertError(await Send(HttpMethod.Put, $"/api/invoices/{id}", new { items = new object[] { new { type = "Rent", description = "x", amount = 1 } } }, s.Landlord),
            HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        var total = edited.GetProperty("totalAmount").GetInt64();

        // BR-58: phải có tài khoản nhận tiền trước khi gửi.
        await AssertError(await Post($"/api/invoices/{id}/send", null, accessToken: s.Landlord), HttpStatusCode.Conflict, "PAYOUT_ACCOUNT_REQUIRED");
        await Api.ExecuteAsync("""
            update users set bank_bin = '970436', bank_name = 'Vietcombank', bank_account_number = '0123456789', bank_account_name = 'NGUYEN VAN A'
            where email = @e
            """, ("e", s.LandlordEmail));
        var sent = await Json(await Post($"/api/invoices/{id}/send", null, accessToken: s.Landlord));
        Assert.Equal(("Sent", Today().AddDays(5).ToString("yyyy-MM-dd")), (sent.GetProperty("status").GetString(), sent.GetProperty("dueDate").GetString()));
        Assert.Equal(1L, await CountNotifications(s.TenantEmail, "InvoiceSent"));
        await AssertError(await Send(HttpMethod.Put, $"/api/invoices/{id}", new { rentAmount = 1 }, s.Landlord), HttpStatusCode.Conflict, "INVOICE_NOT_DRAFT");

        // FR-INV-04: người thuê thấy VietQR đúng số tiền và nội dung.
        var view = await Json(await Send(HttpMethod.Get, $"/api/invoices/{id}", null, s.Tenant));
        var qr = view.GetProperty("vietQr");
        Assert.Equal(total, qr.GetProperty("amount").GetInt64());
        Assert.StartsWith($"https://img.vietqr.io/image/970436-0123456789-compact2.png?amount={total}&addInfo=", qr.GetProperty("imageUrl").GetString());
        Assert.EndsWith($" T{Today():MMyyyy}", qr.GetProperty("content").GetString());

        // FR-INV-05: báo đã chuyển 1.000.000, chủ trọ chỉ nhận 800.000 (xác nhận một phần); có khoản đã xác nhận thì không hủy được.
        await AssertError(await Post($"/api/invoices/{id}/payments", new { amount = total + 1 }, accessToken: s.Tenant), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        var reported = await Json(await Post($"/api/invoices/{id}/payments", new { amount = 1_000_000, proofImageUrl = "https://res.cloudinary.com/x/proof.jpg" }, accessToken: s.Tenant));
        var paymentId = reported.GetProperty("payments")[0].GetProperty("id").GetString();
        Assert.Equal(1L, await CountNotifications(s.LandlordEmail, "PaymentSubmitted"));
        await AssertError(await Post($"/api/invoices/{id}/payments/{paymentId}/confirm", new { }, accessToken: s.Tenant), HttpStatusCode.Forbidden, "FORBIDDEN");
        var partial = await Json(await Post($"/api/invoices/{id}/payments/{paymentId}/confirm", new { amount = 800_000 }, accessToken: s.Landlord));
        Assert.Equal(("PartiallyPaid", 800_000L), (partial.GetProperty("status").GetString(), partial.GetProperty("paidAmount").GetInt64()));
        Assert.Equal(total - 800_000, partial.GetProperty("vietQr").GetProperty("amount").GetInt64());
        await AssertError(await Post($"/api/invoices/{id}/cancel", null, accessToken: s.Landlord), HttpStatusCode.Conflict, "INVOICE_CANNOT_CANCEL");

        // Báo chuyển phần còn lại nhưng chủ trọ không nhận được; sau đó ghi nhận tiền mặt đủ thì Đã thanh toán.
        var second = await Json(await Post($"/api/invoices/{id}/payments", new { }, accessToken: s.Tenant));
        var secondId = second.GetProperty("payments").EnumerateArray().Single(p => p.GetProperty("status").GetString() == "Pending").GetProperty("id").GetString();
        await Post($"/api/invoices/{id}/payments/{secondId}/reject", null, accessToken: s.Landlord);
        Assert.Equal(1L, await CountNotifications(s.TenantEmail, "PaymentRejected"));
        var paid = await Json(await Post($"/api/invoices/{id}/payments/cash", new { }, accessToken: s.Landlord));
        Assert.Equal(("Paid", total, JsonValueKind.Null), (paid.GetProperty("status").GetString(), paid.GetProperty("paidAmount").GetInt64(), paid.GetProperty("vietQr").ValueKind));
        await AssertError(await Post($"/api/invoices/{id}/payments/cash", new { }, accessToken: s.Landlord), HttpStatusCode.Conflict, "INVOICE_NOT_PAYABLE");

        // FR-INV-09: tổng thu theo tháng.
        var income = await Json(await Send(HttpMethod.Get, "/api/landlord/income", null, s.Landlord));
        var month = income.GetProperty("months").EnumerateArray().Single(m => m.GetProperty("month").GetString() == Today().ToString("yyyy-MM"));
        Assert.Equal((total, total), (month.GetProperty("billed").GetInt64(), month.GetProperty("collected").GetInt64()));
        Assert.Empty(income.GetProperty("unpaid").EnumerateArray());
    }

    [Fact]
    public async Task Readings_must_not_go_backwards_unless_the_meter_was_replaced_and_spikes_need_confirmation()
    {
        var s = await Setup(monthsAgo: 4, initial: 1000);
        var p = Enumerable.Range(0, 5).Select(i => Today().AddMonths(i - 4).ToString("yyyy-MM")).ToArray();
        await AssertError(await Reading(s.Landlord, s.Tenancy, Today().AddMonths(-5).ToString("yyyy-MM"), 1000), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        await AssertError(await Reading(s.Landlord, s.Tenancy, Today().AddMonths(1).ToString("yyyy-MM"), 1000), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        for (var i = 1; i <= 3; i++) Assert.Equal(HttpStatusCode.OK, (await Reading(s.Landlord, s.Tenancy, p[i], 1000 + 100 * i)).StatusCode);

        // BR-54: chỉ số mới không nhỏ hơn kỳ trước.
        await AssertError(await Reading(s.Landlord, s.Tenancy, p[4], 1250), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        // Tiêu thụ 700 > 3 × trung bình 100: hỏi lại, xác nhận thì lưu.
        await AssertError(await Reading(s.Landlord, s.Tenancy, p[4], 2000), HttpStatusCode.Conflict, "HIGH_USAGE_CONFIRMATION_REQUIRED");
        Assert.Equal(700, (await Json(await Reading(s.Landlord, s.Tenancy, p[4], 2000, confirm: true))).GetProperty("electricityUsage").GetInt32());

        // Thay đồng hồ: tiêu thụ = (1350 - 1300) + (50 - 0) = 100.
        var replaced = await Json(await Post($"/api/tenancies/{s.Tenancy}/meter-readings",
            new { period = p[4], electricityReading = 50, electricityReplaced = new { oldFinal = 1350, newStart = 0 } }, accessToken: s.Landlord));
        Assert.Equal(100, replaced.GetProperty("electricityUsage").GetInt32());
        await AssertError(await Post($"/api/tenancies/{s.Tenancy}/meter-readings",
            new { period = p[4], electricityReading = 50, electricityReplaced = new { oldFinal = 1350 } }, accessToken: s.Landlord), HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        // FR-INV-08: lịch sử kỳ mới nhất trước, kèm lượng tiêu thụ.
        var history = (await Json(await Send(HttpMethod.Get, $"/api/tenancies/{s.Tenancy}/meter-readings", null, s.Tenant))).EnumerateArray().ToList();
        Assert.Equal([100, 100, 100, 100], history.Where(r => !r.GetProperty("isInitial").GetBoolean()).Select(r => r.GetProperty("electricityUsage").GetInt32()).Reverse());
        Assert.True(history[^1].GetProperty("isInitial").GetBoolean());

        // Chủ trọ đã xác nhận thì người đại diện không gửi đè được.
        await AssertError(await Reading(s.Tenant, s.Tenancy, p[4], 60, photo: "https://res.cloudinary.com/x/m.jpg"), HttpStatusCode.Conflict, "READING_CONFIRMED");
    }

    [Fact]
    public async Task Self_managed_room_bills_by_hand_and_the_representative_marks_it_paid()
    {
        var (rep, _) = await NewTenant();
        var (member, memberEmail) = await NewTenant();
        var t = await Json(await Post("/api/tenancies", new
        {
            displayName = "Phòng 5 hẻm 12", startDate = Today().ToString("yyyy-MM-dd"), monthlyRent = 3_000_000, billingDay = 1,
        }, accessToken: rep));
        var tenancy = t.GetProperty("id").GetString()!;
        await Post("/api/tenancies/join", new { code = t.GetProperty("inviteCode").GetString() }, accessToken: member);

        await AssertError(await Reading(rep, tenancy, Current, 100), HttpStatusCode.Conflict, "SELF_MANAGED_ROOM");
        await AssertError(await CreateInvoice(member, tenancy, Current), HttpStatusCode.Forbidden, "NOT_TENANCY_MANAGER");
        var draft = await Json(await CreateInvoice(rep, tenancy, Current));
        var id = draft.GetProperty("id").GetString();
        Assert.Equal(("Rent", 3_000_000L), (Assert.Single(draft.GetProperty("items").EnumerateArray()).GetProperty("type").GetString(), draft.GetProperty("totalAmount").GetInt64()));

        // BR-59: nhập tay điện, nước; gửi được khi không có tài khoản nhận tiền; không có VietQR.
        await Send(HttpMethod.Put, $"/api/invoices/{id}", new
        {
            items = new object[] { new { type = "Electricity", description = "Điện tháng này", amount = 420_000 }, new { type = "Water", description = "Nước", amount = 80_000 } },
        }, rep);
        var sent = await Json(await Post($"/api/invoices/{id}/send", null, accessToken: rep));
        Assert.Equal((3_500_000L, JsonValueKind.Null), (sent.GetProperty("totalAmount").GetInt64(), sent.GetProperty("vietQr").ValueKind));
        Assert.Equal(1L, await CountNotifications(memberEmail, "InvoiceSent"));

        await AssertError(await Post($"/api/invoices/{id}/payments", new { }, accessToken: member), HttpStatusCode.Conflict, "SELF_MANAGED_ROOM");
        await AssertError(await Post($"/api/invoices/{id}/payments/cash", new { }, accessToken: member), HttpStatusCode.Forbidden, "NOT_TENANCY_MANAGER");
        Assert.Equal("Paid", (await Json(await Post($"/api/invoices/{id}/payments/cash", new { }, accessToken: rep))).GetProperty("status").GetString());
        // "Phòng của tôi" hiện hóa đơn gần nhất.
        var mine = await Json(await Send(HttpMethod.Get, "/api/users/me/tenancy", null, member));
        Assert.Equal("Paid", Assert.Single(mine.GetProperty("recentInvoices").EnumerateArray()).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Job_drafts_on_billing_day_marks_overdue_and_reminds_once_a_day()
    {
        var s = await Setup(billingDay: 1);
        await Reading(s.Landlord, s.Tenancy, Current, 180);
        var job = Api.Services.GetRequiredService<InvoiceJob>();

        // FR-INV-02: tới ngày chốt, đã có chỉ số xác nhận thì tự lập bản nháp; chạy lại không lập trùng.
        await job.RunOnceAsync(CancellationToken.None);
        await job.RunOnceAsync(CancellationToken.None);
        var invoices = (await Json(await Send(HttpMethod.Get, $"/api/tenancies/{s.Tenancy}/invoices", null, s.Landlord))).EnumerateArray().ToList();
        var draft = Assert.Single(invoices);
        Assert.Equal(("Draft", Today().ToString("yyyy-MM")), (draft.GetProperty("status").GetString(), draft.GetProperty("period").GetString()));

        // Hủy bản nháp thì job không tự lập lại; chủ trọ lập lại bằng tay.
        var id = draft.GetProperty("id").GetString();
        await Post($"/api/invoices/{id}/cancel", null, accessToken: s.Landlord);
        await job.RunOnceAsync(CancellationToken.None);
        Assert.Single((await Json(await Send(HttpMethod.Get, $"/api/tenancies/{s.Tenancy}/invoices", null, s.Landlord))).EnumerateArray());
        var again = (await Json(await CreateInvoice(s.Landlord, s.Tenancy, Current))).GetProperty("id").GetString();

        // BR-53, FR-INV-07: quá hạn 3 ngày thì chuyển Quá hạn và nhắc, mỗi ngày tối đa một lần.
        await Api.ExecuteAsync("""
            update users set bank_bin = '970436', bank_name = 'Vietcombank', bank_account_number = '0123456789', bank_account_name = 'NGUYEN VAN A'
            where email = @e
            """, ("e", s.LandlordEmail));
        await Post($"/api/invoices/{again}/send", null, accessToken: s.Landlord);
        await Api.ExecuteAsync("update invoices set due_date = @d where id = @id", ("d", Today().AddDays(-3)), ("id", Guid.Parse(again!)));
        await job.RunOnceAsync(CancellationToken.None);
        await job.RunOnceAsync(CancellationToken.None);
        Assert.Equal("Overdue", (await Json(await Send(HttpMethod.Get, $"/api/invoices/{again}", null, s.Tenant))).GetProperty("status").GetString());
        Assert.Equal(1L, await CountNotifications(s.TenantEmail, "InvoiceReminder"));

        // Quá hạn 4 ngày: không phải mốc nhắc.
        await Api.ExecuteAsync("update invoices set due_date = @d, last_reminder_date = null where id = @id", ("d", Today().AddDays(-4)), ("id", Guid.Parse(again!)));
        await job.RunOnceAsync(CancellationToken.None);
        Assert.Equal(1L, await CountNotifications(s.TenantEmail, "InvoiceReminder"));
    }

    // ---------- Helpers ----------

    private sealed record Scene(string Landlord, string LandlordEmail, string Tenant, string TenantEmail, string Tenancy);

    private DateOnly Today() => DateOnly.FromDateTime(Api.Time.GetUtcNow().UtcDateTime.AddHours(7));

    private string Current => Today().ToString("yyyy-MM");

    /// <summary>Phòng giá 2.500.000, điện 3.500/kWh, nước 100.000/người; lượt thuê bắt đầu đầu tháng trước, người thuê là người đại diện.</summary>
    private async Task<Scene> Setup(int monthsAgo = 1, int initial = 100, int billingDay = 5)
    {
        var (wardId, _) = await CreateWard();
        var landlordEmail = NewEmail();
        var landlord = AccessOf(await CreateVerifiedAccount(landlordEmail, NewPhone(), "Landlord"));
        var room = await CreateRoom(landlord, await CreateProperty(landlord, wardId));
        await Approve(room);
        var (tenant, tenantEmail) = await NewTenant();
        var start = new DateOnly(Today().Year, Today().Month, 1).AddMonths(-monthsAgo);
        var t = await Json(await Post($"/api/landlord/rooms/{room}/tenancy", new
        {
            startDate = start.ToString("yyyy-MM-dd"), billingDay, electricityReading = initial, members = new[] { new { fullName = "Lan", email = tenantEmail } },
        }, accessToken: landlord));
        var invitation = Assert.Single((await Json(await Send(HttpMethod.Get, "/api/users/me/tenancy-invitations", null, tenant))).EnumerateArray());
        await Post($"/api/tenancy-invitations/{invitation.GetProperty("memberId").GetString()}/accept", null, accessToken: tenant);
        return new Scene(landlord, landlordEmail, tenant, tenantEmail, t.GetProperty("id").GetString()!);
    }

    private async Task<(string Token, string Email)> NewTenant()
    {
        var email = NewEmail();
        return (AccessOf(await CreateVerifiedAccount(email)), email);
    }

    private Task<HttpResponseMessage> Reading(string token, string tenancy, string period, int electricity, string? photo = null, bool confirm = false) =>
        Post($"/api/tenancies/{tenancy}/meter-readings", new { period, electricityReading = electricity, photoUrl = photo, confirmHighUsage = confirm }, accessToken: token);

    private Task<HttpResponseMessage> CreateInvoice(string token, string tenancy, string period) =>
        Post($"/api/tenancies/{tenancy}/invoices", new { period }, accessToken: token);

    private Task<long> CountNotifications(string email, string type) => Api.ScalarAsync<long>(
        "select count(*) from notifications n join users u on u.id = n.user_id where u.email = @e and n.type = @t", ("e", email), ("t", type));
}
