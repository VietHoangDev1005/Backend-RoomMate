using System.Net;
using Microsoft.Extensions.Options;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.Exceptions;
using RoomMate.Domain.Settings;
using RoomMate.Infrastructure.ExternalServices;
using RoomMate.Tests.Infrastructure;

namespace RoomMate.Tests;

/// <summary>FR-AUTH-10: đăng nhập bằng Google, Facebook.</summary>
public sealed class ExternalLoginTests(ApiFactory api) : ApiTestBase(api)
{
    [Fact]
    public async Task First_google_sign_in_asks_for_a_role_then_creates_a_verified_account()
    {
        var email = NewEmail();
        var token = Google(email, "Nguyễn Văn An");

        var error = await AssertError(await Post("/api/auth/google", new { token }), HttpStatusCode.BadRequest, "REGISTRATION_REQUIRED");
        Assert.True(error.GetProperty("errors").TryGetProperty("role", out _));
        Assert.Equal(0L, await Api.ScalarAsync<long>("select count(*) from users where email = @e", ("e", email)));

        await AssertError(await Post("/api/auth/google", new { token, role = "Landlord", acceptTerms = true }), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        var created = await Json(await Post("/api/auth/google", new { token, role = "Tenant", acceptTerms = true }));
        var user = created.GetProperty("user");
        Assert.Equal(("Tenant", "Nguyễn Văn An", true), (user.GetProperty("role").GetString(), user.GetProperty("fullName").GetString(),
            user.GetProperty("isVerified").GetBoolean()));
        Assert.False(string.IsNullOrEmpty(AccessOf(created)));

        // Lần sau chỉ cần token, nhận ra theo mã Google (kể cả khi email bên Google đã đổi).
        Api.ExternalLogins.Tokens[token] = Api.ExternalLogins.Tokens[token] with { Email = NewEmail() };
        var again = await Json(await Post("/api/auth/google", new { token }));
        Assert.Equal(user.GetProperty("id").GetString(), again.GetProperty("user").GetProperty("id").GetString());
        // Tài khoản tạo bằng Google chưa có mật khẩu dùng được (đặt bằng Quên mật khẩu).
        await AssertError(await Post("/api/auth/login", new { account = email, password = GoodPassword }), HttpStatusCode.Unauthorized, "INVALID_CREDENTIALS");
    }

    [Fact]
    public async Task Facebook_sign_in_links_to_the_existing_account_with_the_same_email()
    {
        var email = NewEmail();
        var session = await CreateVerifiedAccount(email);

        var linked = await Json(await Post("/api/auth/facebook", new { token = Facebook(email, "Lan") }));
        Assert.Equal(session.GetProperty("user").GetProperty("id").GetString(), linked.GetProperty("user").GetProperty("id").GetString());
        Assert.NotNull(await Api.ScalarAsync<string>("select facebook_id from users where email = @e", ("e", email)));
        // Mật khẩu cũ vẫn dùng được.
        Assert.Equal(HttpStatusCode.OK, (await Post("/api/auth/login", new { account = email, password = GoodPassword })).StatusCode);

        // Email đã gắn một tài khoản Facebook khác thì không gắn thêm.
        await AssertError(await Post("/api/auth/facebook", new { token = Facebook(email, "Người khác") }), HttpStatusCode.Conflict, "EXTERNAL_ACCOUNT_CONFLICT");
    }

    [Fact]
    public async Task A_pending_registration_with_the_same_email_is_taken_over_and_its_password_dropped()
    {
        // Ai đó đăng ký trước bằng email của người khác nhưng không xác minh được OTP.
        var email = NewEmail();
        Assert.Equal(HttpStatusCode.Created, (await Register(Tenant(email))).StatusCode);

        var created = await Json(await Post("/api/auth/google",
            new { token = Google(email, "Chủ email"), role = "Landlord", phone = NewPhone(), acceptTerms = true }));
        var user = created.GetProperty("user");
        Assert.Equal(("Landlord", true), (user.GetProperty("role").GetString(), user.GetProperty("isVerified").GetBoolean()));
        Assert.Equal(1L, await Api.ScalarAsync<long>("select count(*) from users where email = @e", ("e", email)));
        await AssertError(await Post("/api/auth/login", new { account = email, password = GoodPassword }), HttpStatusCode.Unauthorized, "INVALID_CREDENTIALS");
    }

    [Fact]
    public async Task Invalid_tokens_missing_or_unverified_emails_and_locked_accounts_are_refused()
    {
        await AssertError(await Post("/api/auth/google", new { token = "not-a-real-token" }), HttpStatusCode.Unauthorized, "INVALID_EXTERNAL_TOKEN");
        await AssertError(await Post("/api/auth/google", new { token = "" }), HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        // Token Google không dùng được ở /facebook.
        await AssertError(await Post("/api/auth/facebook", new { token = Google(NewEmail(), "A") }), HttpStatusCode.Unauthorized, "INVALID_EXTERNAL_TOKEN");

        await AssertError(await Post("/api/auth/facebook", new { token = Facebook(null, "Không email"), role = "Tenant", acceptTerms = true }),
            HttpStatusCode.BadRequest, "EXTERNAL_EMAIL_REQUIRED");
        await AssertError(await Post("/api/auth/google", new { token = Google(NewEmail(), "B", verified: false), role = "Tenant", acceptTerms = true }),
            HttpStatusCode.BadRequest, "EXTERNAL_EMAIL_NOT_VERIFIED");

        var email = NewEmail();
        await CreateVerifiedAccount(email);
        await Api.ExecuteAsync("update users set status = 'Locked', lock_reason = 'Spam', locked_at = now() where email = @e", ("e", email));
        await AssertError(await Post("/api/auth/google", new { token = Google(email, "C") }), HttpStatusCode.Forbidden, "ACCOUNT_LOCKED");
    }

    [Fact]
    public async Task Real_verifier_refuses_when_not_configured_or_the_token_is_malformed()
    {
        var empty = new ExternalLoginVerifier(Options.Create(new GoogleAuthSettings()), Options.Create(new FacebookAuthSettings()));
        Assert.Equal("EXTERNAL_LOGIN_NOT_CONFIGURED", (await Assert.ThrowsAsync<AppException>(() => empty.VerifyGoogleAsync("x", CancellationToken.None))).Code);
        Assert.Equal("EXTERNAL_LOGIN_NOT_CONFIGURED", (await Assert.ThrowsAsync<AppException>(() => empty.VerifyFacebookAsync("x", CancellationToken.None))).Code);

        // Token sai định dạng bị từ chối trước khi gọi mạng.
        var google = new ExternalLoginVerifier(Options.Create(new GoogleAuthSettings { WebClientId = "123.apps.googleusercontent.com" }),
            Options.Create(new FacebookAuthSettings()));
        Assert.Equal("INVALID_EXTERNAL_TOKEN", (await Assert.ThrowsAsync<AppException>(() => google.VerifyGoogleAsync("abc.def.ghi", CancellationToken.None))).Code);
    }

    // ---------- Helpers ----------

    private string Google(string email, string name, bool verified = true) =>
        Add(new ExternalIdentity(ExternalLoginProvider.Google, "g-" + Guid.NewGuid().ToString("N"), email, verified, name, "https://lh3.googleusercontent.com/a/x"));

    private string Facebook(string? email, string name) =>
        Add(new ExternalIdentity(ExternalLoginProvider.Facebook, "fb-" + Guid.NewGuid().ToString("N"), email, email is not null, name, null));

    private string Add(ExternalIdentity identity)
    {
        var token = "token-" + Guid.NewGuid().ToString("N");
        Api.ExternalLogins.Tokens[token] = identity;
        return token;
    }
}
