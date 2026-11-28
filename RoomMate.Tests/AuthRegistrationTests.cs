using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RoomMate.Infrastructure.DBContext;
using RoomMate.Tests.Infrastructure;

namespace RoomMate.Tests;

/// <summary>Kiểm thử luồng đăng ký + OTP qua HTTP thật (FR-AUTH-01, BR-01 đến BR-05, BR-08, BR-09).</summary>
public sealed class AuthRegistrationTests(ApiFactory api) : ApiTestBase(api)
{
    // ---------- Đăng ký hợp lệ ----------

    [Fact]
    public async Task Register_valid_tenant_saves_unverified_user_and_stores_otp_in_redis()
    {
        var email = NewEmail();
        var res = await Register(new { role = "Tenant", email = email.ToUpperInvariant(), password = GoodPassword, fullName = "  Nguyễn   Văn An ", acceptTerms = true });

        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var body = await Json(res);
        Assert.Equal(email, body.GetProperty("email").GetString());
        Assert.Equal(4, body.GetProperty("sendsRemaining").GetInt32());
        Assert.Equal(TimeSpan.FromSeconds(60), body.GetProperty("expiresAt").GetDateTime() - Api.Time.GetUtcNow().UtcDateTime);

        Assert.False(await Api.ScalarAsync<bool>("select is_verified from users where email = @e", ("e", email)));
        Assert.Equal("Nguyễn Văn An", await Api.ScalarAsync<string>("select full_name from users where email = @e", ("e", email)));
        Assert.Equal("Tenant", await Api.ScalarAsync<string>("select role from users where email = @e", ("e", email)));
        Assert.StartsWith("AQAAAA", await Api.ScalarAsync<string>("select password_hash from users where email = @e", ("e", email)));

        var code = Api.Emails.LastCodeFor(email);
        Assert.Matches(@"^\d{6}$", code);
        var stored = await Api.OtpStore.GetAsync("Register", email);
        Assert.NotNull(stored);
        Assert.Equal(code, stored.Code);
        Assert.Equal(0, stored.FailedAttempts);
        Assert.Null(await Api.ScalarAsync<string>("select to_regclass('public.otp_codes')::text"));

        var mail = Api.Emails.LastTo(email);
        Assert.Equal($"{code} is your RoomMate verification code", mail.Subject);
        Assert.Contains($">{code}</td>", mail.HtmlBody);
        Assert.Contains("This code expires in <strong style=\"color:#111827;\">1 minute</strong>", mail.HtmlBody);
        Assert.Contains("This code expires in 1 minute.", mail.TextBody);
        Assert.Contains(email, mail.HtmlBody);
        Assert.Equal(1L, await Api.ScalarAsync<long>("select count(*) from external_logs where provider = 'Smtp' and success and user_id = (select id from users where email = @e)", ("e", email)));
    }

    [Fact]
    public async Task Register_landlord_normalizes_phone_to_e164()
    {
        var email = NewEmail();
        var res = await Register(new { role = "landlord", email, password = GoodPassword, fullName = "Chủ trọ", phone = "090 123.4567", acceptTerms = true });

        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        Assert.Equal("+84901234567", await Api.ScalarAsync<string>("select phone from users where email = @e", ("e", email)));
        Assert.Equal("Landlord", await Api.ScalarAsync<string>("select role from users where email = @e", ("e", email)));
    }

    [Fact]
    public async Task Email_is_always_english_and_html_encodes_user_input()
    {
        var email = NewEmail();
        await Register(new { role = "Tenant", email, password = GoodPassword, fullName = "<b>Hacker</b>", language = "Vi", acceptTerms = true });

        var mail = Api.Emails.LastTo(email);
        Assert.EndsWith("is your RoomMate verification code", mail.Subject);
        Assert.Contains("Verify your email address", mail.HtmlBody);
        Assert.Contains("&lt;b&gt;Hacker&lt;/b&gt;", mail.HtmlBody);
        Assert.DoesNotContain("<b>Hacker</b>", mail.HtmlBody);
    }

    // ---------- Dữ liệu không hợp lệ ----------

    [Theory]
    [InlineData("Admin", "x@example.com", GoodPassword, "Tên", null, true, "role")]
    [InlineData("Tenant", "not-an-email", GoodPassword, "Tên", null, true, "email")]
    [InlineData("Tenant", "a..b@example.com", GoodPassword, "Tên", null, true, "email")]
    [InlineData("Tenant", "a@example", GoodPassword, "Tên", null, true, "email")]
    [InlineData("Tenant", "Name <a@example.com>", GoodPassword, "Tên", null, true, "email")]
    [InlineData("Tenant", "a@example.com", "short1!", "Tên", null, true, "password")]
    [InlineData("Tenant", "a@example.com", "NoDigits!!", "Tên", null, true, "password")]
    [InlineData("Tenant", "a@example.com", "NoSpecial123", "Tên", null, true, "password")]
    [InlineData("Tenant", "a@example.com", "12345678!", "Tên", null, true, "password")]
    [InlineData("Tenant", "a@example.com", GoodPassword, "   ", null, true, "fullName")]
    [InlineData("Landlord", "a@example.com", GoodPassword, "Tên", null, true, "phone")]
    [InlineData("Tenant", "a@example.com", GoodPassword, "Tên", "0123456789", true, "phone")]
    [InlineData("Tenant", "a@example.com", GoodPassword, "Tên", "09012345678", true, "phone")]
    [InlineData("Tenant", "a@example.com", GoodPassword, "Tên", null, false, "acceptTerms")]
    public async Task Register_invalid_input_returns_400_with_field_error(
        string role, string email, string password, string fullName, string? phone, bool acceptTerms, string field)
    {
        var res = await Register(new { role, email, password, fullName, phone, acceptTerms });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        var body = await Json(res);
        Assert.Equal("VALIDATION_FAILED", body.GetProperty("code").GetString());
        Assert.True(body.GetProperty("errors").TryGetProperty(field, out _), $"missing error for {field}: {body}");
    }

    [Fact]
    public async Task Register_password_of_64_chars_is_accepted_and_65_is_rejected()
    {
        var ok = await Register(new { role = "Tenant", email = NewEmail(), password = "a1!" + new string('x', 61), fullName = "A", acceptTerms = true });
        var tooLong = await Register(new { role = "Tenant", email = NewEmail(), password = "a1!" + new string('x', 62), fullName = "A", acceptTerms = true });

        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
    }

    // ---------- Xác minh OTP ----------

    [Fact]
    public async Task Verify_correct_code_activates_account_and_returns_tokens()
    {
        var email = NewEmail();
        await Register(Tenant(email));

        var res = await Verify(email, Api.Emails.LastCodeFor(email));

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await Json(res);
        Assert.Equal("Your email has been verified. Welcome to RoomMate!", body.GetProperty("message").GetString());
        Assert.Equal(3, body.GetProperty("accessToken").GetString()!.Split('.').Length);
        Assert.True(body.GetProperty("user").GetProperty("isVerified").GetBoolean());
        Assert.Equal(TimeSpan.FromMinutes(15), body.GetProperty("accessTokenExpiresAt").GetDateTime() - Api.Time.GetUtcNow().UtcDateTime);
        Assert.Equal(TimeSpan.FromDays(30), body.GetProperty("refreshTokenExpiresAt").GetDateTime() - Api.Time.GetUtcNow().UtcDateTime);

        Assert.True(await Api.ScalarAsync<bool>("select is_verified from users where email = @e", ("e", email)));
        var storedRefresh = await Api.ScalarAsync<string>("select token_hash from refresh_tokens where user_id = (select id from users where email = @e)", ("e", email));
        Assert.NotEqual(body.GetProperty("refreshToken").GetString(), storedRefresh);
        Assert.Null(await Api.OtpStore.GetAsync("Register", email));

        var again = await Verify(email, Api.Emails.LastCodeFor(email));
        await AssertError(again, HttpStatusCode.Conflict, "EMAIL_ALREADY_VERIFIED");
    }

    [Fact]
    public async Task Register_with_already_verified_email_in_any_case_is_rejected()
    {
        var email = NewEmail();
        await Register(Tenant(email));
        await Verify(email, Api.Emails.LastCodeFor(email));

        var res = await Register(Tenant(email.ToUpperInvariant()));

        await AssertError(res, HttpStatusCode.Conflict, "EMAIL_ALREADY_REGISTERED");
    }

    [Fact]
    public async Task Register_with_phone_of_verified_account_is_rejected()
    {
        var first = NewEmail();
        await Register(new { role = "Landlord", email = first, password = GoodPassword, fullName = "A", phone = "0912345678", acceptTerms = true });
        await Verify(first, Api.Emails.LastCodeFor(first));

        var res = await Register(new { role = "Tenant", email = NewEmail(), password = GoodPassword, fullName = "B", phone = "+84912345678", acceptTerms = true });

        await AssertError(res, HttpStatusCode.Conflict, "PHONE_ALREADY_REGISTERED");
    }

    [Fact]
    public async Task Wrong_code_counts_attempts_and_fifth_wrong_attempt_invalidates_the_code()
    {
        var email = NewEmail();
        await Register(Tenant(email));
        var code = Api.Emails.LastCodeFor(email);
        var wrong = code == "000000" ? "111111" : "000000";

        for (var left = 4; left >= 1; left--)
        {
            var res = await Verify(email, wrong);
            var body = await AssertError(res, HttpStatusCode.BadRequest, "OTP_INCORRECT");
            Assert.Contains($"You have {left} attempt", body.GetProperty("message").GetString());
        }

        await AssertError(await Verify(email, wrong), HttpStatusCode.BadRequest, "OTP_ATTEMPTS_EXCEEDED");
        // Mã đã hết hiệu lực: nhập đúng cũng bị từ chối.
        await AssertError(await Verify(email, code), HttpStatusCode.BadRequest, "OTP_ATTEMPTS_EXCEEDED");
    }

    [Fact]
    public async Task Code_expires_after_one_minute_and_only_the_latest_code_is_valid()
    {
        var email = NewEmail();
        await Register(Tenant(email));
        var firstCode = Api.Emails.LastCodeFor(email);

        Api.Time.Advance(TimeSpan.FromSeconds(61));
        await AssertError(await Verify(email, firstCode), HttpStatusCode.BadRequest, "OTP_EXPIRED");

        var resend = await Resend(email);
        Assert.Equal(HttpStatusCode.OK, resend.StatusCode);
        Assert.Equal(3, (await Json(resend)).GetProperty("sendsRemaining").GetInt32());
        var secondCode = Api.Emails.LastCodeFor(email);

        if (secondCode != firstCode)
            await AssertError(await Verify(email, firstCode), HttpStatusCode.BadRequest, "OTP_INCORRECT");
        Assert.Equal(HttpStatusCode.OK, (await Verify(email, secondCode)).StatusCode);
    }

    [Fact]
    public async Task Verify_rejects_badly_formatted_code_and_unknown_email()
    {
        var email = NewEmail();
        await Register(Tenant(email));

        await AssertError(await Verify(email, "12a456"), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        await AssertError(await Verify(email, "12345"), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        await AssertError(await Verify(NewEmail(), "123456"), HttpStatusCode.NotFound, "REGISTRATION_NOT_FOUND");
    }

    // ---------- Gửi lại OTP và các giới hạn ----------

    [Fact]
    public async Task Resend_within_60_seconds_is_rejected_with_retry_after()
    {
        var email = NewEmail();
        await Register(Tenant(email));
        Api.Time.Advance(TimeSpan.FromSeconds(20));

        var res = await Resend(email);

        var body = await AssertError(res, HttpStatusCode.TooManyRequests, "OTP_RESEND_TOO_SOON");
        Assert.Equal(40, body.GetProperty("retryAfterSeconds").GetInt32());
        Assert.Equal("40", res.Headers.RetryAfter?.ToString());
        Assert.Equal(1, Api.Emails.CountTo(email));
    }

    [Fact]
    public async Task Sixth_send_locks_email_for_24_hours_and_deletes_pending_account()
    {
        var email = NewEmail();
        await Register(Tenant(email));
        for (var i = 0; i < 4; i++)
        {
            Api.Time.Advance(TimeSpan.FromSeconds(61));
            Assert.Equal(HttpStatusCode.OK, (await Resend(email)).StatusCode);
        }

        Assert.Equal(5, Api.Emails.CountTo(email));
        Api.Time.Advance(TimeSpan.FromSeconds(61));
        var sixth = await Resend(email);

        var body = await AssertError(sixth, HttpStatusCode.TooManyRequests, "EMAIL_LOCKED");
        Assert.Equal(24 * 3600, body.GetProperty("retryAfterSeconds").GetInt32());
        Assert.Equal(0L, await Api.ScalarAsync<long>("select count(*) from users where email = @e", ("e", email)));
        // Redis lưu thời điểm theo mili giây.
        Assert.Equal(Api.Time.GetUtcNow().UtcDateTime.AddHours(24), (await Api.OtpStore.GetLockedUntilAsync("Register", email))!.Value, TimeSpan.FromMilliseconds(1));
        Assert.Null(await Api.OtpStore.GetAsync("Register", email));

        // Trong 24 giờ không đăng ký lại được bằng email này.
        Api.Time.Advance(TimeSpan.FromHours(23));
        await AssertError(await Register(Tenant(email)), HttpStatusCode.TooManyRequests, "EMAIL_LOCKED");

        // Sau 24 giờ đăng ký lại được.
        Api.Time.Advance(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.Created, (await Register(Tenant(email))).StatusCode);
    }

    [Fact]
    public async Task Fifth_wrong_attempt_on_fifth_code_locks_email()
    {
        var email = NewEmail();
        await Register(Tenant(email));
        for (var i = 0; i < 4; i++)
        {
            Api.Time.Advance(TimeSpan.FromSeconds(61));
            await Resend(email);
        }

        var wrong = Api.Emails.LastCodeFor(email) == "000000" ? "111111" : "000000";
        for (var i = 0; i < 4; i++) await Verify(email, wrong);
        var last = await Verify(email, wrong);

        await AssertError(last, HttpStatusCode.TooManyRequests, "EMAIL_LOCKED");
        Assert.Equal(0L, await Api.ScalarAsync<long>("select count(*) from users where email = @e", ("e", email)));
    }

    [Fact]
    public async Task One_ip_can_request_at_most_5_codes_per_24_hours()
    {
        var ip = NewIp();
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Created, (await Register(Tenant(NewEmail()), ip)).StatusCode);

        await AssertError(await Register(Tenant(NewEmail()), ip), HttpStatusCode.TooManyRequests, "OTP_IP_LIMIT_REACHED");
        Assert.Equal(HttpStatusCode.Created, (await Register(Tenant(NewEmail()), NewIp())).StatusCode);
    }

    [Fact]
    public async Task Registering_again_with_pending_email_replaces_the_old_record()
    {
        var email = NewEmail();
        await Register(new { role = "Tenant", email, password = GoodPassword, fullName = "Old Name", acceptTerms = true });
        var oldCode = Api.Emails.LastCodeFor(email);
        Api.Time.Advance(TimeSpan.FromSeconds(61));

        var res = await Register(new { role = "Landlord", email, password = GoodPassword, fullName = "New Name", phone = "0371234567", acceptTerms = true });

        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        Assert.Equal(3, (await Json(res)).GetProperty("sendsRemaining").GetInt32());
        Assert.Equal(1L, await Api.ScalarAsync<long>("select count(*) from users where email = @e", ("e", email)));
        Assert.Equal("New Name", await Api.ScalarAsync<string>("select full_name from users where email = @e", ("e", email)));
        Assert.Equal("Landlord", await Api.ScalarAsync<string>("select role from users where email = @e", ("e", email)));
        var newCode = Api.Emails.LastCodeFor(email);
        if (newCode != oldCode)
            await AssertError(await Verify(email, oldCode), HttpStatusCode.BadRequest, "OTP_INCORRECT");
    }

    [Fact]
    public async Task Email_send_failure_returns_503_and_does_not_count_as_a_send()
    {
        var email = NewEmail();
        Api.Emails.FailNext = true;

        var res = await Register(Tenant(email));

        await AssertError(res, HttpStatusCode.ServiceUnavailable, "EMAIL_SEND_FAILED");
        Assert.Null(await Api.OtpStore.GetAsync("Register", email));
        Assert.Equal(0, await Api.OtpStore.CountSendsAsync("Register", email, Api.Time.GetUtcNow().UtcDateTime.AddHours(-24)));
        Assert.Equal(1L, await Api.ScalarAsync<long>("select count(*) from external_logs where provider = 'Smtp' and not success and user_id = (select id from users where email = @e)", ("e", email)));

        // Gửi lại được ngay vì lần lỗi không tính.
        var resend = await Resend(email);
        Assert.Equal(HttpStatusCode.OK, resend.StatusCode);
        Assert.Equal(4, (await Json(resend)).GetProperty("sendsRemaining").GetInt32());
    }

    [Fact]
    public async Task Email_of_account_deleted_less_than_24_hours_ago_cannot_register()
    {
        var email = NewEmail();
        await Register(Tenant(email));
        await Verify(email, Api.Emails.LastCodeFor(email));
        var now = Api.Time.GetUtcNow().UtcDateTime;
        await Api.ExecuteAsync("update users set deleted_at = @d where email = @e", ("d", now), ("e", email));

        await AssertError(await Register(Tenant(email)), HttpStatusCode.Conflict, "ACCOUNT_RECENTLY_DELETED");

        Api.Time.Advance(TimeSpan.FromHours(24) + TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.Created, (await Register(Tenant(email))).StatusCode);
    }

    [Fact]
    public async Task Parallel_wrong_guesses_cannot_exceed_five_counted_attempts()
    {
        var email = NewEmail();
        await Register(Tenant(email));
        var code = Api.Emails.LastCodeFor(email);
        var guesses = Enumerable.Range(0, 30).Select(i => ((int.Parse(code) + 1 + i) % 1_000_000).ToString("D6"));

        var results = await Task.WhenAll(guesses.Select(g => Verify(email, g)));

        // Redis tăng lượt nguyên tử trước khi so mã: trong 30 lần đoán song song chỉ đúng 5 lần được so, còn lại bị chặn.
        Assert.All(results, r => Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode));
        var bodies = await Task.WhenAll(results.Select(Json));
        Assert.Equal(5, bodies.Count(b => b.GetProperty("message").GetString()!.StartsWith("Incorrect verification code")));
        // Mã đúng cũng không dùng được nữa.
        await AssertError(await Verify(email, code), HttpStatusCode.BadRequest, "OTP_ATTEMPTS_EXCEEDED");
    }
}
