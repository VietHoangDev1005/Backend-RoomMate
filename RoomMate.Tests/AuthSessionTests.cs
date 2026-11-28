using System.Net;
using System.Text.Json;
using RoomMate.Tests.Infrastructure;

namespace RoomMate.Tests;

/// <summary>Đăng nhập, phiên, đăng xuất, quên và đổi mật khẩu (FR-AUTH-02 đến FR-AUTH-05, BR-05, BR-06, BR-07).</summary>
public sealed class AuthSessionTests(ApiFactory api) : ApiTestBase(api)
{
    private const string NewPassword = "Phongmoi#2027";

    // ---------- Đăng nhập (FR-AUTH-02, BR-05) ----------

    [Fact]
    public async Task Login_accepts_email_in_any_case_or_phone_number()
    {
        var email = NewEmail();
        var phone = NewPhone();
        await CreateVerifiedAccount(email, phone, "Landlord");

        var byEmail = await Login(email.ToUpperInvariant(), GoodPassword);
        var byPhone = await Login(phone[..3] + " " + phone[3..6] + " " + phone[6..], GoodPassword);

        Assert.Equal(HttpStatusCode.OK, byEmail.StatusCode);
        Assert.Equal(HttpStatusCode.OK, byPhone.StatusCode);
        var body = await Json(byPhone);
        Assert.Equal(email, body.GetProperty("user").GetProperty("email").GetString());
        Assert.Equal("+84" + phone[1..], body.GetProperty("user").GetProperty("phone").GetString());
        Assert.NotNull(await Api.ScalarAsync<DateTime?>("select last_login_at from users where email = @e", ("e", email)));
    }

    [Fact]
    public async Task Wrong_password_and_unknown_account_return_the_same_error()
    {
        var email = NewEmail();
        await CreateVerifiedAccount(email);

        var wrongPassword = await AssertError(await Login(email, "Wrong@123"), HttpStatusCode.Unauthorized, "INVALID_CREDENTIALS");
        var unknownEmail = await AssertError(await Login(NewEmail(), GoodPassword), HttpStatusCode.Unauthorized, "INVALID_CREDENTIALS");
        var unknownPhone = await AssertError(await Login(NewPhone(), GoodPassword), HttpStatusCode.Unauthorized, "INVALID_CREDENTIALS");
        var garbage = await AssertError(await Login("not-an-account", GoodPassword), HttpStatusCode.Unauthorized, "INVALID_CREDENTIALS");

        var message = wrongPassword.GetProperty("message").GetString();
        Assert.Equal("Incorrect email, phone number or password.", message);
        Assert.All(new[] { unknownEmail, unknownPhone, garbage }, b => Assert.Equal(message, b.GetProperty("message").GetString()));
    }

    [Fact]
    public async Task Missing_fields_return_validation_errors()
    {
        var body = await AssertError(await Post("/api/auth/login", new { account = "", password = "" }), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        Assert.True(body.GetProperty("errors").TryGetProperty("account", out _));
        Assert.True(body.GetProperty("errors").TryGetProperty("password", out _));
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_sign_in_for_15_minutes()
    {
        var email = NewEmail();
        await CreateVerifiedAccount(email);

        for (var i = 0; i < 4; i++)
            await AssertError(await Login(email, "Wrong@123"), HttpStatusCode.Unauthorized, "INVALID_CREDENTIALS");
        var fifth = await AssertError(await Login(email, "Wrong@123"), HttpStatusCode.TooManyRequests, "LOGIN_LOCKED");
        Assert.Equal(15 * 60, fifth.GetProperty("retryAfterSeconds").GetInt32());

        // Đúng mật khẩu cũng không vào được khi đang bị khóa.
        Api.Time.Advance(TimeSpan.FromMinutes(14));
        await AssertError(await Login(email, GoodPassword), HttpStatusCode.TooManyRequests, "LOGIN_LOCKED");

        Api.Time.Advance(TimeSpan.FromMinutes(1) + TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.OK, (await Login(email, GoodPassword)).StatusCode);
        Assert.Equal(0, await Api.ScalarAsync<int>("select failed_login_count from users where email = @e", ("e", email)));
    }

    [Fact]
    public async Task Successful_sign_in_resets_the_consecutive_failure_count()
    {
        var email = NewEmail();
        await CreateVerifiedAccount(email);

        for (var i = 0; i < 4; i++) await Login(email, "Wrong@123");
        Assert.Equal(HttpStatusCode.OK, (await Login(email, GoodPassword)).StatusCode);
        for (var i = 0; i < 4; i++)
            await AssertError(await Login(email, "Wrong@123"), HttpStatusCode.Unauthorized, "INVALID_CREDENTIALS");
    }

    [Fact]
    public async Task Parallel_wrong_passwords_are_checked_at_most_five_times()
    {
        var email = NewEmail();
        await CreateVerifiedAccount(email);

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => Login(email, $"Wrong@{i}00")));
        var bodies = await Task.WhenAll(results.Select(Json));

        Assert.Equal(4, bodies.Count(b => b.GetProperty("code").GetString() == "INVALID_CREDENTIALS"));
        Assert.Equal(16, bodies.Count(b => b.GetProperty("code").GetString() == "LOGIN_LOCKED"));
        await AssertError(await Login(email, GoodPassword), HttpStatusCode.TooManyRequests, "LOGIN_LOCKED");
    }

    [Fact]
    public async Task Unverified_account_cannot_sign_in()
    {
        var email = NewEmail();
        await Register(Tenant(email));

        await AssertError(await Login(email, GoodPassword), HttpStatusCode.Forbidden, "ACCOUNT_NOT_VERIFIED");
        // Sai mật khẩu vẫn báo lỗi chung, không lộ tài khoản đang chờ xác minh.
        await AssertError(await Login(email, "Wrong@123"), HttpStatusCode.Unauthorized, "INVALID_CREDENTIALS");
    }

    [Fact]
    public async Task Locked_account_sees_the_reason_and_its_sessions_stop_working()
    {
        var email = NewEmail();
        var session = await CreateVerifiedAccount(email);
        await Api.ExecuteAsync("update users set status = 'Locked', lock_reason = @r, locked_at = now() where email = @e",
            ("r", "Posting fake listings"), ("e", email));

        var login = await AssertError(await Login(email, GoodPassword), HttpStatusCode.Forbidden, "ACCOUNT_LOCKED");
        Assert.Equal("Your account has been locked. Reason: Posting fake listings", login.GetProperty("message").GetString());
        await AssertError(await Refresh(RefreshOf(session)), HttpStatusCode.Forbidden, "ACCOUNT_LOCKED");
        Assert.Equal(0L, await ActiveSessions(email));
    }

    // ---------- Phiên và đăng xuất (BR-06, FR-AUTH-05) ----------

    [Fact]
    public async Task Refresh_rotates_the_token_and_reusing_an_old_token_revokes_every_session()
    {
        var email = NewEmail();
        var first = await CreateVerifiedAccount(email);

        var refreshed = await Refresh(RefreshOf(first));
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        var second = await Json(refreshed);
        Assert.NotEqual(RefreshOf(first), RefreshOf(second));
        Assert.Equal(1L, await ActiveSessions(email));

        // Dùng lại token đã đổi: coi như bị đánh cắp, mọi phiên bị thu hồi, kể cả token mới.
        await AssertError(await Refresh(RefreshOf(first)), HttpStatusCode.Unauthorized, "SESSION_REVOKED");
        await AssertError(await Refresh(RefreshOf(second)), HttpStatusCode.Unauthorized, "SESSION_REVOKED");
        Assert.Equal(0L, await ActiveSessions(email));
    }

    [Fact]
    public async Task Refresh_token_expires_after_30_days_and_unknown_token_is_rejected()
    {
        var email = NewEmail();
        var session = await CreateVerifiedAccount(email);

        await AssertError(await Refresh("not-a-real-token"), HttpStatusCode.Unauthorized, "INVALID_REFRESH_TOKEN");
        Api.Time.Advance(TimeSpan.FromDays(30) + TimeSpan.FromSeconds(1));
        await AssertError(await Refresh(RefreshOf(session)), HttpStatusCode.Unauthorized, "SESSION_EXPIRED");
    }

    [Fact]
    public async Task Logout_revokes_only_the_current_device()
    {
        var email = NewEmail();
        var phone = await CreateVerifiedAccount(email);
        var laptop = await Json(await Login(email, GoodPassword));

        Assert.Equal(HttpStatusCode.NoContent, (await Post("/api/auth/logout", new { refreshToken = RefreshOf(phone) })).StatusCode);
        // Đăng xuất lần hai vẫn thành công.
        Assert.Equal(HttpStatusCode.NoContent, (await Post("/api/auth/logout", new { refreshToken = RefreshOf(phone) })).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await Refresh(RefreshOf(laptop))).StatusCode);
        Assert.Equal(1L, await ActiveSessions(email));
    }

    [Fact]
    public async Task Logout_all_requires_an_access_token_and_revokes_every_session()
    {
        var email = NewEmail();
        var phone = await CreateVerifiedAccount(email);
        var laptop = await Json(await Login(email, GoodPassword));

        await AssertError(await Post("/api/auth/logout-all", null), HttpStatusCode.Unauthorized, "UNAUTHORIZED");
        await AssertError(await Post("/api/auth/logout-all", null, accessToken: "bad.token.value"), HttpStatusCode.Unauthorized, "UNAUTHORIZED");

        var res = await Post("/api/auth/logout-all", null, accessToken: AccessOf(laptop));

        Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
        Assert.Equal(0L, await ActiveSessions(email));
        await AssertError(await Refresh(RefreshOf(phone)), HttpStatusCode.Unauthorized, "SESSION_REVOKED");
    }

    [Fact]
    public async Task Access_token_stops_working_after_15_minutes()
    {
        var session = await CreateVerifiedAccount(NewEmail());

        Api.Time.Advance(TimeSpan.FromMinutes(15) + TimeSpan.FromSeconds(31));

        await AssertError(await Post("/api/auth/logout-all", null, accessToken: AccessOf(session)), HttpStatusCode.Unauthorized, "UNAUTHORIZED");
    }

    // ---------- Quên mật khẩu (FR-AUTH-03) ----------

    [Fact]
    public async Task Forgot_password_by_phone_masks_the_email_and_reset_sets_a_new_password()
    {
        var email = NewEmail();
        var phone = NewPhone();
        var session = await CreateVerifiedAccount(email, phone, "Landlord");

        var forgot = await Post("/api/auth/password/forgot", new { account = phone });

        Assert.Equal(HttpStatusCode.OK, forgot.StatusCode);
        var body = await Json(forgot);
        var masked = body.GetProperty("email").GetString()!;
        Assert.Equal(email[0] + new string('*', email.IndexOf('@') - 2) + email[email.IndexOf('@') - 1] + email[email.IndexOf('@')..], masked);
        Assert.DoesNotContain(email, body.GetRawText());
        var mail = Api.Emails.LastTo(email);
        Assert.EndsWith("is your RoomMate password reset code", mail.Subject);
        Assert.Contains("Reset your password", mail.HtmlBody);

        var reset = await Post("/api/auth/password/reset", new { account = phone, code = Api.Emails.LastCodeFor(email), newPassword = NewPassword });

        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        await AssertError(await Login(email, GoodPassword), HttpStatusCode.Unauthorized, "INVALID_CREDENTIALS");
        Assert.Equal(HttpStatusCode.OK, (await Login(email, NewPassword)).StatusCode);
        // BR-06: phiên cũ bị thu hồi.
        await AssertError(await Refresh(RefreshOf(session)), HttpStatusCode.Unauthorized, "SESSION_REVOKED");
    }

    [Fact]
    public async Task Forgot_password_for_unknown_or_unverified_account_returns_404()
    {
        var pending = NewEmail();
        await Register(Tenant(pending));

        await AssertError(await Post("/api/auth/password/forgot", new { account = NewEmail() }), HttpStatusCode.NotFound, "ACCOUNT_NOT_FOUND");
        await AssertError(await Post("/api/auth/password/forgot", new { account = pending }), HttpStatusCode.NotFound, "ACCOUNT_NOT_FOUND");
        await AssertError(await Post("/api/auth/password/forgot", new { account = "123" }), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    [Fact]
    public async Task Reset_password_validates_code_and_new_password_and_unlocks_sign_in()
    {
        var email = NewEmail();
        await CreateVerifiedAccount(email);
        for (var i = 0; i < 5; i++) await Login(email, "Wrong@123");
        await Post("/api/auth/password/forgot", new { account = email });
        var code = Api.Emails.LastCodeFor(email);
        var wrong = code == "000000" ? "111111" : "000000";

        var weak = await AssertError(await Post("/api/auth/password/reset", new { account = email, code, newPassword = "weak" }),
            HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        Assert.True(weak.GetProperty("errors").TryGetProperty("newPassword", out _));
        await AssertError(await Post("/api/auth/password/reset", new { account = email, code = wrong, newPassword = NewPassword }),
            HttpStatusCode.BadRequest, "OTP_INCORRECT");

        Assert.Equal(HttpStatusCode.OK, (await Post("/api/auth/password/reset", new { account = email, code, newPassword = NewPassword })).StatusCode);
        // Đặt lại mật khẩu bỏ khóa đăng nhập; mã đã dùng thì không dùng lại được.
        Assert.Equal(HttpStatusCode.OK, (await Login(email, NewPassword)).StatusCode);
        await AssertError(await Post("/api/auth/password/reset", new { account = email, code, newPassword = "Another#2028" }),
            HttpStatusCode.BadRequest, "OTP_INVALID");
    }

    [Fact]
    public async Task Forgot_password_resend_respects_the_60_second_cooldown()
    {
        var email = NewEmail();
        await CreateVerifiedAccount(email);

        Assert.Equal(HttpStatusCode.OK, (await Post("/api/auth/password/forgot", new { account = email })).StatusCode);
        await AssertError(await Post("/api/auth/password/forgot", new { account = email }), HttpStatusCode.TooManyRequests, "OTP_RESEND_TOO_SOON");
    }

    // ---------- Đổi mật khẩu (FR-AUTH-04) ----------

    [Fact]
    public async Task Change_password_checks_current_password_and_signs_out_other_devices()
    {
        var email = NewEmail();
        var phone = await CreateVerifiedAccount(email);
        var laptop = await Json(await Login(email, GoodPassword));
        var token = AccessOf(laptop);

        await AssertError(await Post("/api/auth/password/change", new { currentPassword = GoodPassword, newPassword = NewPassword }),
            HttpStatusCode.Unauthorized, "UNAUTHORIZED");
        await AssertError(await Post("/api/auth/password/change", new { currentPassword = "Wrong@123", newPassword = NewPassword }, accessToken: token),
            HttpStatusCode.BadRequest, "CURRENT_PASSWORD_INCORRECT");
        await AssertError(await Post("/api/auth/password/change", new { currentPassword = GoodPassword, newPassword = GoodPassword }, accessToken: token),
            HttpStatusCode.BadRequest, "PASSWORD_UNCHANGED");
        await AssertError(await Post("/api/auth/password/change", new { currentPassword = GoodPassword, newPassword = "nodigits!!" }, accessToken: token),
            HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        var changed = await Post("/api/auth/password/change", new { currentPassword = GoodPassword, newPassword = NewPassword }, accessToken: token);

        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var fresh = await Json(changed);
        Assert.Equal(1L, await ActiveSessions(email));
        await AssertError(await Refresh(RefreshOf(phone)), HttpStatusCode.Unauthorized, "SESSION_REVOKED");
        await AssertError(await Refresh(RefreshOf(laptop)), HttpStatusCode.Unauthorized, "SESSION_REVOKED");
        // Phiên vừa cấp bị thu hồi theo luật dùng lại token ở trên, nên đăng nhập lại để kiểm tra mật khẩu mới.
        Assert.False(string.IsNullOrEmpty(RefreshOf(fresh)));
        Assert.Equal(HttpStatusCode.OK, (await Login(email, NewPassword)).StatusCode);
        await AssertError(await Login(email, GoodPassword), HttpStatusCode.Unauthorized, "INVALID_CREDENTIALS");
    }

    // ---------- Helpers ----------

    private Task<HttpResponseMessage> Login(string account, string password) => Post("/api/auth/login", new { account, password });

    private Task<HttpResponseMessage> Refresh(string refreshToken) => Post("/api/auth/refresh", new { refreshToken });

    private Task<long> ActiveSessions(string email) =>
        Api.ScalarAsync<long>("select count(*) from refresh_tokens where revoked_at is null and user_id = (select id from users where email = @e)", ("e", email));
}
