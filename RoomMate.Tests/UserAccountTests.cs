using System.Net;
using Microsoft.Extensions.DependencyInjection;
using RoomMate.Presentation.BackgroundServices;
using RoomMate.Tests.Infrastructure;

namespace RoomMate.Tests;

/// <summary>Hồ sơ, tài khoản nhận tiền, đổi email, xóa tài khoản và job dọn tài khoản chưa xác minh (FR-AUTH-06 đến 09, BR-08, BR-09).</summary>
public sealed class UserAccountTests(ApiFactory api) : ApiTestBase(api)
{
    private const string Me = "/api/users/me";

    // ---------- Hồ sơ (FR-AUTH-06) ----------

    [Fact]
    public async Task Profile_requires_sign_in()
    {
        await AssertError(await Send(HttpMethod.Get, Me, null, null), HttpStatusCode.Unauthorized, "UNAUTHORIZED");
    }

    [Fact]
    public async Task Tenant_updates_profile_including_campus_and_reads_it_back()
    {
        var email = NewEmail();
        var token = AccessOf(await CreateVerifiedAccount(email));
        var campusId = await CreateCampus(hidden: false);
        var phone = NewPhone();

        var res = await Send(HttpMethod.Put, Me, new
        {
            fullName = "  Trần   Thị Bình ",
            phone,
            avatarUrl = "https://res.cloudinary.com/demo/image/upload/avatar.jpg",
            gender = "female",
            dateOfBirth = "2004-05-10",
            language = "vi",
            campusId,
        }, token);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await Json(await Send(HttpMethod.Get, Me, null, token));
        Assert.Equal("Trần Thị Bình", body.GetProperty("fullName").GetString());
        Assert.Equal("+84" + phone[1..], body.GetProperty("phone").GetString());
        Assert.Equal("Female", body.GetProperty("gender").GetString());
        Assert.Equal("2004-05-10", body.GetProperty("dateOfBirth").GetString());
        Assert.Equal("Vi", body.GetProperty("language").GetString());
        Assert.Equal("Trường Đại học Bách khoa", body.GetProperty("campus").GetProperty("schoolName").GetString());
        Assert.False(body.GetProperty("hasPayoutAccount").GetBoolean());
    }

    [Fact]
    public async Task Profile_update_validates_every_field()
    {
        var token = AccessOf(await CreateVerifiedAccount(NewEmail()));
        var tomorrow = DateOnly.FromDateTime(Api.Time.GetUtcNow().UtcDateTime).AddDays(1).ToString("yyyy-MM-dd");

        var body = await AssertError(await Send(HttpMethod.Put, Me, new
        {
            fullName = "",
            phone = "0123",
            avatarUrl = "http://insecure.example.com/a.jpg",
            gender = "unknown",
            dateOfBirth = tomorrow,
            language = "fr",
        }, token), HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        var errors = body.GetProperty("errors");
        foreach (var field in new[] { "fullName", "phone", "avatarUrl", "gender", "dateOfBirth", "language" })
            Assert.True(errors.TryGetProperty(field, out _), $"missing error for {field}");
    }

    [Fact]
    public async Task Landlord_must_keep_a_phone_number_and_cannot_set_a_campus()
    {
        var token = AccessOf(await CreateVerifiedAccount(NewEmail(), NewPhone(), "Landlord"));

        var body = await AssertError(await Send(HttpMethod.Put, Me, new
        {
            fullName = "Chủ trọ",
            phone = "",
            language = "En",
            campusId = await CreateCampus(hidden: false),
        }, token), HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        Assert.True(body.GetProperty("errors").TryGetProperty("phone", out _));
        Assert.True(body.GetProperty("errors").TryGetProperty("campusId", out _));
    }

    [Fact]
    public async Task Phone_of_another_account_and_hidden_campus_are_rejected()
    {
        var takenPhone = NewPhone();
        await CreateVerifiedAccount(NewEmail(), takenPhone, "Landlord");
        var token = AccessOf(await CreateVerifiedAccount(NewEmail()));

        await AssertError(await Send(HttpMethod.Put, Me, new { fullName = "A", phone = takenPhone, language = "En" }, token),
            HttpStatusCode.Conflict, "PHONE_ALREADY_REGISTERED");
        await AssertError(await Send(HttpMethod.Put, Me, new { fullName = "A", language = "En", campusId = await CreateCampus(hidden: true) }, token),
            HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    // ---------- Tài khoản nhận tiền (FR-AUTH-07) ----------

    [Fact]
    public async Task Payout_account_is_normalized_for_vietqr_and_can_be_removed()
    {
        var token = AccessOf(await CreateVerifiedAccount(NewEmail()));
        const string url = Me + "/payout-account";

        await AssertError(await Send(HttpMethod.Get, url, null, token), HttpStatusCode.NotFound, "PAYOUT_ACCOUNT_NOT_FOUND");

        var saved = await Send(HttpMethod.Put, url, new
        {
            bankBin = "970436",
            bankName = "Vietcombank",
            accountNumber = "0123 456 789",
            accountName = "  Nguyễn Văn   Đức ",
        }, token);

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var body = await Json(await Send(HttpMethod.Get, url, null, token));
        Assert.Equal("0123456789", body.GetProperty("accountNumber").GetString());
        Assert.Equal("NGUYEN VAN DUC", body.GetProperty("accountName").GetString());
        Assert.True((await Json(await Send(HttpMethod.Get, Me, null, token))).GetProperty("hasPayoutAccount").GetBoolean());

        Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Delete, url, null, token)).StatusCode);
        await AssertError(await Send(HttpMethod.Get, url, null, token), HttpStatusCode.NotFound, "PAYOUT_ACCOUNT_NOT_FOUND");
    }

    [Fact]
    public async Task Payout_account_validation()
    {
        var token = AccessOf(await CreateVerifiedAccount(NewEmail()));

        var body = await AssertError(await Send(HttpMethod.Put, Me + "/payout-account", new
        {
            bankBin = "97043",
            bankName = "",
            accountNumber = "12ab",
            accountName = "Nguyen 123",
        }, token), HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        foreach (var field in new[] { "bankBin", "bankName", "accountNumber", "accountName" })
            Assert.True(body.GetProperty("errors").TryGetProperty(field, out _), $"missing error for {field}");
    }

    // ---------- Đổi email (FR-AUTH-08) ----------

    [Fact]
    public async Task Change_email_sends_code_to_the_new_address_and_switches_sign_in()
    {
        var oldEmail = NewEmail();
        var newEmail = NewEmail();
        var token = AccessOf(await CreateVerifiedAccount(oldEmail));

        var sent = await Post(Me + "/email/change", new { newEmail = newEmail.ToUpperInvariant(), currentPassword = GoodPassword }, accessToken: token);

        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        var mail = Api.Emails.LastTo(newEmail);
        Assert.EndsWith("is your RoomMate email confirmation code", mail.Subject);
        Assert.Contains("Confirm your new email address", mail.HtmlBody);
        var code = Api.Emails.LastCodeFor(newEmail);
        var wrong = code == "000000" ? "111111" : "000000";

        await AssertError(await Post(Me + "/email/verify", new { newEmail, code = wrong }, accessToken: token), HttpStatusCode.BadRequest, "OTP_INCORRECT");
        var verified = await Post(Me + "/email/verify", new { newEmail, code }, accessToken: token);

        Assert.Equal(HttpStatusCode.OK, verified.StatusCode);
        Assert.Equal(newEmail, (await Json(verified)).GetProperty("email").GetString());
        Assert.Equal(HttpStatusCode.OK, (await Post("/api/auth/login", new { account = newEmail, password = GoodPassword })).StatusCode);
        await AssertError(await Post("/api/auth/login", new { account = oldEmail, password = GoodPassword }), HttpStatusCode.Unauthorized, "INVALID_CREDENTIALS");
    }

    [Fact]
    public async Task Change_email_checks_password_and_that_the_address_is_new_and_free()
    {
        var email = NewEmail();
        var other = NewEmail();
        await CreateVerifiedAccount(other);
        var token = AccessOf(await CreateVerifiedAccount(email));

        await AssertError(await Post(Me + "/email/change", new { newEmail = NewEmail(), currentPassword = "Wrong@123" }, accessToken: token),
            HttpStatusCode.BadRequest, "CURRENT_PASSWORD_INCORRECT");
        await AssertError(await Post(Me + "/email/change", new { newEmail = email, currentPassword = GoodPassword }, accessToken: token),
            HttpStatusCode.BadRequest, "EMAIL_UNCHANGED");
        await AssertError(await Post(Me + "/email/change", new { newEmail = other, currentPassword = GoodPassword }, accessToken: token),
            HttpStatusCode.Conflict, "EMAIL_ALREADY_REGISTERED");
        await AssertError(await Post(Me + "/email/change", new { newEmail = "bad-email", currentPassword = GoodPassword }, accessToken: token),
            HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    // ---------- Xóa tài khoản (FR-AUTH-09, BR-08) ----------

    [Fact]
    public async Task Delete_account_hides_the_profile_and_blocks_the_email_for_24_hours()
    {
        var email = NewEmail();
        var session = await CreateVerifiedAccount(email);
        var token = AccessOf(session);

        await AssertError(await Send(HttpMethod.Delete, Me, new { password = "Wrong@123" }, token), HttpStatusCode.BadRequest, "PASSWORD_INCORRECT");
        Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Delete, Me, new { password = GoodPassword }, token)).StatusCode);

        Assert.Equal("Deleted user", await Api.ScalarAsync<string>("select full_name from users where email = @e", ("e", email)));
        await AssertError(await Send(HttpMethod.Get, Me, null, token), HttpStatusCode.Unauthorized, "UNAUTHORIZED");
        await AssertError(await Post("/api/auth/login", new { account = email, password = GoodPassword }), HttpStatusCode.Unauthorized, "INVALID_CREDENTIALS");
        await AssertError(await Post("/api/auth/refresh", new { refreshToken = RefreshOf(session) }), HttpStatusCode.Unauthorized, "SESSION_REVOKED");
        await AssertError(await Register(Tenant(email)), HttpStatusCode.Conflict, "ACCOUNT_RECENTLY_DELETED");
    }

    [Fact]
    public async Task Cannot_delete_while_in_an_active_tenancy_or_with_an_unsettled_balance()
    {
        var email = NewEmail();
        var token = AccessOf(await CreateVerifiedAccount(email));
        var userId = await Api.ScalarAsync<Guid>("select id from users where email = @e", ("e", email));

        var tenancyId = Guid.NewGuid();
        await Api.ExecuteAsync("""
            insert into tenancies (id, created_by_id, display_name, start_date, monthly_rent, billing_day)
            values (@t, @u, 'Self-managed room', current_date - 30, 2000000, 5)
            """, ("t", tenancyId), ("u", userId));
        var memberId = Guid.NewGuid();
        var friendId = Guid.NewGuid();
        await Api.ExecuteAsync("""
            insert into tenancy_members (id, tenancy_id, user_id, display_name, is_representative, status, joined_at)
            values (@m, @t, @u, 'Me', true, 'Active', current_date - 30),
                   (@f, @t, null, 'Friend', false, 'Active', current_date - 30)
            """, ("m", memberId), ("f", friendId), ("t", tenancyId), ("u", userId));

        await AssertError(await Send(HttpMethod.Delete, Me, new { password = GoodPassword }, token), HttpStatusCode.Conflict, "ACTIVE_TENANCY");

        // Lượt thuê kết thúc nhưng bạn cùng phòng còn nợ mình 100.000 đ.
        await Api.ExecuteAsync("update tenancies set status = 'Ended', end_date = current_date where id = @t", ("t", tenancyId));
        var expenseId = Guid.NewGuid();
        await Api.ExecuteAsync("""
            insert into shared_expenses (id, tenancy_id, kind, title, category, amount, paid_by_member_id, expense_date, split_type, status, created_by_id)
            values (@x, @t, 'Expense', 'Groceries', 'Groceries', 100000, @m, current_date, 'Exact', 'Confirmed', @u);
            insert into expense_shares (expense_id, member_id, amount) values (@x, @f, 100000);
            """, ("x", expenseId), ("t", tenancyId), ("m", memberId), ("f", friendId), ("u", userId));

        await AssertError(await Send(HttpMethod.Delete, Me, new { password = GoodPassword }, token), HttpStatusCode.Conflict, "OUTSTANDING_BALANCE");

        // Bạn trả nợ (đã xác nhận): số dư về 0, xóa được.
        await Api.ExecuteAsync("""
            insert into shared_expenses (id, tenancy_id, kind, amount, paid_by_member_id, expense_date, status, created_by_id)
            values (@s, @t, 'Settlement', 100000, @f, current_date, 'Confirmed', @u);
            insert into expense_shares (expense_id, member_id, amount) values (@s, @m, 100000);
            """, ("s", Guid.NewGuid()), ("t", tenancyId), ("f", friendId), ("m", memberId), ("u", userId));

        Assert.Equal(HttpStatusCode.NoContent, (await Send(HttpMethod.Delete, Me, new { password = GoodPassword }, token)).StatusCode);
    }

    [Fact]
    public async Task Admin_account_cannot_be_deleted_from_the_app()
    {
        var email = NewEmail();
        var token = AccessOf(await CreateVerifiedAccount(email));
        await Api.ExecuteAsync("update users set role = 'Admin' where email = @e", ("e", email));

        await AssertError(await Send(HttpMethod.Delete, Me, new { password = GoodPassword }, token), HttpStatusCode.Forbidden, "ADMIN_CANNOT_BE_DELETED");
    }

    // ---------- Job nền (BR-09) ----------

    [Fact]
    public async Task Cleanup_job_deletes_only_unverified_accounts_older_than_12_hours()
    {
        var stale = NewEmail();
        var verified = NewEmail();
        await Register(Tenant(stale));
        await CreateVerifiedAccount(verified);

        Api.Time.Advance(TimeSpan.FromHours(12) + TimeSpan.FromSeconds(1));
        var fresh = NewEmail();
        await Register(Tenant(fresh));

        var deleted = await Api.Services.GetRequiredService<UnverifiedAccountCleanupJob>().RunOnceAsync(CancellationToken.None);

        Assert.True(deleted >= 1);
        Assert.Equal(0L, await CountUsers(stale));
        Assert.Equal(1L, await CountUsers(verified));
        Assert.Equal(1L, await CountUsers(fresh));
    }

    // ---------- Helpers ----------

    private Task<long> CountUsers(string email) => Api.ScalarAsync<long>("select count(*) from users where email = @e", ("e", email));

    private async Task<Guid> CreateCampus(bool hidden)
    {
        var wardId = Random.Shared.Next(100_000, 900_000);
        var campusId = Guid.NewGuid();
        await Api.ExecuteAsync("""
            insert into wards (id, code, name, kind, province_code, province_name, province_kind)
            values (@w, @c, 'Phường Thử', 'Ward', 'T01', 'Thành phố Thử', 'City');
            insert into campuses (id, school_name, school_short_name, name, address, ward_id, location, is_hidden)
            values (@id, 'Trường Đại học Bách khoa', 'HCMUT', 'Cơ sở 1', '268 Lý Thường Kiệt', @w,
                    ST_SetSRID(ST_MakePoint(106.6576, 10.7726), 4326)::geography, @h);
            """, ("w", wardId), ("c", "W" + wardId), ("id", campusId), ("h", hidden));
        return campusId;
    }
}
