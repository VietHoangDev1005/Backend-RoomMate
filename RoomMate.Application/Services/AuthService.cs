using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Application.Validators;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;
using RoomMate.Domain.Entities;
using RoomMate.Domain.Enums;
using RoomMate.Domain.Exceptions;
using RoomMate.Domain.Settings;

namespace RoomMate.Application.Services;

/// <summary>
/// Tài khoản và xác thực (FR-AUTH-01 đến FR-AUTH-05, BR-01 đến BR-09). OTP lưu trên Redis (IOtpStore).
/// Quy tắc OTP (đăng ký và đặt lại mật khẩu): mã 6 số hiệu lực 1 phút, chỉ mã mới nhất dùng được; mỗi mã sai 5 lần thì
/// hết hiệu lực; gửi lại cách nhau 60 giây; mỗi email và mỗi IP gửi tối đa 5 lần trong 24 giờ; gửi đủ 5 lần mà chưa xác
/// minh thì khóa email 24 giờ (khi đăng ký thì xóa luôn bản ghi chưa xác minh).
/// </summary>
public sealed class AuthService(
    IUserRepository users,
    IOtpStore otpStore,
    IRefreshTokenRepository refreshTokens,
    IExternalLogRepository externalLogs,
    IUnitOfWork unitOfWork,
    IEmailSender emailSender,
    IPasswordHashService passwordHasher,
    ITokenService tokenService,
    IExternalLoginVerifier externalLogins,
    IOptions<OtpSettings> otpOptions,
    IOptions<LoginSettings> loginOptions,
    TimeProvider timeProvider) : IAuthService
{
    private readonly OtpSettings _otp = otpOptions.Value;
    private readonly LoginSettings _login = loginOptions.Value;

    // Băm giả để tài khoản không tồn tại cũng mất thời gian kiểm tra mật khẩu như tài khoản thật (không lộ email nào đã đăng ký).
    private static string? _dummyPasswordHash;

    // ---------- Đăng ký (FR-AUTH-01) ----------

    public async Task<OtpSentResponse> RegisterAsync(RegisterRequest request, ClientInfo client, CancellationToken ct)
    {
        var input = AuthValidator.ValidateRegister(request);
        var now = Now();

        await EnsureEmailNotLockedAsync(OtpPurpose.Register, input.Email, now);

        if (await users.IsRecentlyDeletedAsync(input.Email, input.Phone, now.AddHours(-_otp.DeletedAccountReuseHours), ct))
            throw new AppException(409, "ACCOUNT_RECENTLY_DELETED",
                $"This email or phone number belonged to an account that was deleted less than {_otp.DeletedAccountReuseHours} hours ago. Please try again later.");

        var existing = await users.GetByEmailAsync(input.Email, ct);
        if (existing is { IsVerified: true })
            throw new AppException(409, "EMAIL_ALREADY_REGISTERED", "This email is already registered. Please sign in instead.");

        if (input.Phone is not null && await users.IsPhoneTakenAsync(input.Phone, existing?.Id, ct))
            throw new AppException(409, "PHONE_ALREADY_REGISTERED", "This phone number is already registered.");

        var sentBefore = await EnsureCanSendAsync(OtpPurpose.Register, input.Email, existing, client.IpAddress, now, ct);

        // BR-09: đăng ký lại bằng email đang chờ xác minh thì bản ghi cũ được thay bằng thông tin mới
        // (giữ nguyên dòng để không đụng unique index email; số lần gửi OTP vẫn được tính theo email).
        var user = existing ?? new User { Id = Guid.CreateVersion7() };
        user.Role = input.Role;
        user.Email = input.Email;
        user.Phone = input.Phone;
        user.PasswordHash = passwordHasher.Hash(input.Password);
        user.FullName = input.FullName;
        user.Language = input.Language;
        user.TermsAcceptedAt = now;
        user.IsVerified = false;
        user.Status = UserStatus.Active;
        user.CreatedAt = now;
        user.UpdatedAt = now;
        if (existing is null) users.Add(user);
        await unitOfWork.SaveChangesAsync(ct);

        return await SendOtpAsync(OtpPurpose.Register, user.Email, user.Email, user, client, now, sentBefore, user.Email,
            "Registration received. A 6-digit verification code has been sent to your email.", ct);
    }

    public async Task<OtpSentResponse> ResendRegisterOtpAsync(ResendOtpRequest request, ClientInfo client, CancellationToken ct)
    {
        var email = AuthValidator.ValidateEmailOnly(request.Email);
        var now = Now();

        await EnsureEmailNotLockedAsync(OtpPurpose.Register, email, now);
        var user = await GetPendingUserAsync(email, ct);
        var sentBefore = await EnsureCanSendAsync(OtpPurpose.Register, email, user, client.IpAddress, now, ct);

        return await SendOtpAsync(OtpPurpose.Register, user.Email, user.Email, user, client, now, sentBefore, user.Email,
            "A new 6-digit verification code has been sent to your email.", ct);
    }

    public async Task<AuthResponse> VerifyRegisterOtpAsync(VerifyOtpRequest request, ClientInfo client, CancellationToken ct)
    {
        var (email, code) = AuthValidator.ValidateVerify(request);
        var now = Now();

        await EnsureEmailNotLockedAsync(OtpPurpose.Register, email, now);
        var user = await GetPendingUserAsync(email, ct);
        await VerifyCodeAsync(OtpPurpose.Register, email, code, user, now, ct);

        user.IsVerified = true;
        user.VerifiedAt = now;
        user.LastLoginAt = now;
        user.UpdatedAt = now;

        // Kích hoạt xong thì đăng nhập luôn (mục 3 của SRS).
        return await IssueSessionAsync(user, client, now, "Your email has been verified. Welcome to RoomMate!", ct);
    }

    // ---------- Đăng nhập, phiên, đăng xuất (FR-AUTH-02, FR-AUTH-05, BR-05, BR-06, BR-07) ----------

    public async Task<AuthResponse> LoginAsync(LoginRequest request, ClientInfo client, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.Account)) errors["account"] = ["Email or phone number is required."];
        if (string.IsNullOrEmpty(request.Password)) errors["password"] = ["Password is required."];
        if (errors.Count > 0) throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.") { Errors = errors };

        var now = Now();
        var (email, phone) = AuthValidator.ParseAccount(request.Account);
        var user = email is not null ? await users.GetByEmailAsync(email, ct)
            : phone is not null ? await users.GetByPhoneAsync(phone, ct)
            : null;

        // Sai email, sai số hay sai mật khẩu đều báo chung một câu, để không lộ tài khoản nào đã đăng ký.
        if (user is null)
        {
            passwordHasher.Verify(_dummyPasswordHash ??= passwordHasher.Hash("RoomMate-dummy-password-1!"), request.Password!);
            throw InvalidCredentials();
        }

        var attempt = await users.TryReserveLoginAttemptAsync(user.Id, now, _login.MaxFailedAttempts, ct);
        if (attempt is null)
            throw LoginLocked(user.LoginLockedUntil is { } until && until > now ? until - now : TimeSpan.FromMinutes(_login.LockMinutes));

        if (!passwordHasher.Verify(user.PasswordHash, request.Password!))
        {
            if (attempt >= _login.MaxFailedAttempts)
            {
                await users.LockLoginAsync(user.Id, now.AddMinutes(_login.LockMinutes), ct);
                throw LoginLocked(TimeSpan.FromMinutes(_login.LockMinutes));
            }

            throw InvalidCredentials();
        }

        await users.ResetLoginAttemptsAsync(user.Id, now, ct);

        if (!user.IsVerified)
            throw new AppException(403, "ACCOUNT_NOT_VERIFIED", "Please verify your email address before signing in.");
        if (user.Status == UserStatus.Locked)
            throw AccountLocked(user);

        return await IssueSessionAsync(user, client, now, "Signed in successfully.", ct);
    }

    // ---------- Đăng nhập Google, Facebook (FR-AUTH-10) ----------

    public async Task<AuthResponse> ExternalLoginAsync(string provider, ExternalLoginRequest request, ClientInfo client, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Token) || request.Token.Length > 8192)
            throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.")
            { Errors = new Dictionary<string, string[]> { ["token"] = ["The sign-in token is required."] } };
        var identity = provider == ExternalLoginProvider.Google
            ? await externalLogins.VerifyGoogleAsync(request.Token.Trim(), ct)
            : await externalLogins.VerifyFacebookAsync(request.Token.Trim(), ct);
        var now = Now();

        var user = await users.GetByExternalIdAsync(provider, identity.ProviderUserId, ct);
        if (user is null)
        {
            // Chỉ gắn hoặc tạo tài khoản theo email mà Google/Facebook đã xác minh là của người này.
            if (identity.Email is null)
                throw new AppException(400, "EXTERNAL_EMAIL_REQUIRED",
                    $"Your {provider} account does not share an email address. Allow email access or sign up with email.");
            if (!identity.EmailVerified)
                throw new AppException(400, "EXTERNAL_EMAIL_NOT_VERIFIED", $"Your {provider} email address is not verified.");

            var existing = await users.GetByEmailAsync(identity.Email, ct);
            if (existing is { IsVerified: true })
            {
                if ((provider == ExternalLoginProvider.Google ? existing.GoogleId : existing.FacebookId) is not null)
                    throw new AppException(409, "EXTERNAL_ACCOUNT_CONFLICT", $"This email is already linked to another {provider} account.");
                SetExternalId(existing, provider, identity.ProviderUserId);
                existing.UpdatedAt = now;
                user = existing;
            }
            else
            {
                user = await CreateExternalUserAsync(provider, identity, existing, request, now, ct);
            }
            // Hai request cùng lúc: unique index của email, google_id, facebook_id chặn bản thứ hai (409).
            await unitOfWork.SaveChangesAsync(ct);
        }

        if (user.Status == UserStatus.Locked) throw AccountLocked(user);
        await users.ResetLoginAttemptsAsync(user.Id, now, ct);
        return await IssueSessionAsync(user, client, now, "Signed in successfully.", ct);
    }

    /// <summary>
    /// Lần đầu đăng nhập: tạo tài khoản đã xác minh (Google/Facebook đã xác minh email). Cần vai trò và đồng ý điều khoản như đăng ký
    /// thường (BR-01, BR-02); thiếu vai trò thì trả 400 REGISTRATION_REQUIRED để app hỏi rồi gửi lại cùng token.
    /// Bản đăng ký chưa xác minh trùng email bị thay (kể cả mật khẩu do ai đó đặt trước), vì chủ email vừa chứng minh là mình.
    /// Mật khẩu ngẫu nhiên không ai biết: muốn đăng nhập bằng mật khẩu thì dùng Quên mật khẩu để đặt.
    /// </summary>
    private async Task<User> CreateExternalUserAsync(string provider, ExternalIdentity identity, User? pending, ExternalLoginRequest request,
        DateTime now, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        string? role = null;
        if (string.Equals(request.Role?.Trim(), UserRole.Tenant, StringComparison.OrdinalIgnoreCase)) role = UserRole.Tenant;
        else if (string.Equals(request.Role?.Trim(), UserRole.Landlord, StringComparison.OrdinalIgnoreCase)) role = UserRole.Landlord;
        else errors["role"] = ["Role must be either 'Tenant' or 'Landlord'."];
        string? phone = null;
        if (!string.IsNullOrWhiteSpace(request.Phone))
        {
            phone = AuthValidator.NormalizeVietnamesePhone(request.Phone);
            if (phone is null) errors["phone"] = ["Phone number must be a valid Vietnamese mobile number (10 digits starting with 03, 05, 07, 08 or 09)."];
        }
        else if (role == UserRole.Landlord) errors["phone"] = ["Phone number is required for landlords."];
        var language = string.Equals(request.Language?.Trim(), AppLanguage.En, StringComparison.OrdinalIgnoreCase) ? AppLanguage.En : AppLanguage.Vi;
        if (!request.AcceptTerms) errors["acceptTerms"] = ["You must accept the Terms of Service and Privacy Policy."];
        if (errors.Count > 0)
            throw role is null
                ? new AppException(400, "REGISTRATION_REQUIRED", "Choose your role and accept the terms to create your account.") { Errors = errors }
                : new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.") { Errors = errors };

        if (await users.IsRecentlyDeletedAsync(identity.Email!, phone, now.AddHours(-_otp.DeletedAccountReuseHours), ct))
            throw new AppException(409, "ACCOUNT_RECENTLY_DELETED",
                $"This email or phone number belonged to an account that was deleted less than {_otp.DeletedAccountReuseHours} hours ago. Please try again later.");
        if (phone is not null && await users.IsPhoneTakenAsync(phone, pending?.Id, ct))
            throw new AppException(409, "PHONE_ALREADY_REGISTERED", "This phone number is already registered.");

        var user = pending ?? new User { Id = Guid.CreateVersion7() };
        var name = string.Join(' ', identity.FullName.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        user.Role = role!;
        user.Email = identity.Email!;
        user.Phone = phone;
        user.PasswordHash = passwordHasher.Hash(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        user.FullName = name.Length is > 0 and <= 100 ? name : identity.Email!.Split('@')[0];
        user.AvatarUrl = identity.AvatarUrl is { Length: <= 500 } avatar && avatar.StartsWith("https://") ? avatar : null;
        user.Language = language;
        user.TermsAcceptedAt = now;
        user.IsVerified = true;
        user.VerifiedAt = now;
        user.Status = UserStatus.Active;
        user.CreatedAt = now;
        user.UpdatedAt = now;
        SetExternalId(user, provider, identity.ProviderUserId);
        if (pending is null) users.Add(user);
        return user;
    }

    private static void SetExternalId(User user, string provider, string providerUserId)
    {
        if (provider == ExternalLoginProvider.Google) user.GoogleId = providerUserId;
        else user.FacebookId = providerUserId;
    }

    public async Task<AuthResponse> RefreshAsync(RefreshTokenRequest request, ClientInfo client, CancellationToken ct)
    {
        var token = RequireRefreshToken(request);
        var now = Now();

        var stored = await refreshTokens.GetByHashAsync(tokenService.HashRefreshToken(token), ct)
            ?? throw new AppException(401, "INVALID_REFRESH_TOKEN", "Your session is invalid. Please sign in again.");

        // BR-06: token đã đổi rồi mà còn bị dùng lại là dấu hiệu bị đánh cắp: thu hồi mọi phiên của người dùng.
        if (stored.RevokedAt is not null)
        {
            await refreshTokens.RevokeAllAsync(stored.UserId, now, ct);
            throw SessionRevoked();
        }

        if (stored.ExpiresAt <= now)
            throw new AppException(401, "SESSION_EXPIRED", "Your session has expired. Please sign in again.");

        var user = await users.GetByIdAsync(stored.UserId, ct);
        if (user is null || user.Status == UserStatus.Locked)
        {
            await refreshTokens.RevokeAllAsync(stored.UserId, now, ct);
            throw user is null ? SessionRevoked() : AccountLocked(user);
        }

        var newTokenId = Guid.CreateVersion7();
        if (!await refreshTokens.TryRevokeAsync(stored.Id, now, newTokenId, ct))
        {
            // Một request khác vừa dùng chính token này.
            await refreshTokens.RevokeAllAsync(stored.UserId, now, ct);
            throw SessionRevoked();
        }

        return await IssueSessionAsync(user, client, now, "Session refreshed.", ct, newTokenId, stored);
    }

    public async Task LogoutAsync(RefreshTokenRequest request, CancellationToken ct)
    {
        var token = RequireRefreshToken(request);
        var stored = await refreshTokens.GetByHashAsync(tokenService.HashRefreshToken(token), ct);
        // Không báo token có tồn tại hay không; đăng xuất lần hai cũng thành công.
        if (stored is not null) await refreshTokens.TryRevokeAsync(stored.Id, Now(), null, ct);
    }

    public Task LogoutAllAsync(Guid userId, CancellationToken ct) => refreshTokens.RevokeAllAsync(userId, Now(), ct);

    // ---------- Quên mật khẩu, đổi mật khẩu (FR-AUTH-03, FR-AUTH-04) ----------

    public async Task<OtpSentResponse> ForgotPasswordAsync(ForgotPasswordRequest request, ClientInfo client, CancellationToken ct)
    {
        var (email, phone) = AuthValidator.ValidateAccount(request.Account);
        var now = Now();

        var user = await FindVerifiedUserAsync(email, phone, ct)
            ?? throw new AppException(404, "ACCOUNT_NOT_FOUND", "No account was found with this email or phone number.");

        await EnsureEmailNotLockedAsync(OtpPurpose.ResetPassword, user.Email, now);
        var sentBefore = await EnsureCanSendAsync(OtpPurpose.ResetPassword, user.Email, pendingUser: null, client.IpAddress, now, ct);

        // Người dùng có thể nhập số điện thoại: chỉ trả email đã che một phần.
        var masked = MaskEmail(user.Email);
        return await SendOtpAsync(OtpPurpose.ResetPassword, user.Email, user.Email, user, client, now, sentBefore, masked,
            $"A 6-digit password reset code has been sent to {masked}.", ct);
    }

    public async Task<MessageResponse> ResetPasswordAsync(ResetPasswordRequest request, ClientInfo client, CancellationToken ct)
    {
        var (email, phone) = AuthValidator.ValidateAccount(request.Account);
        var code = AuthValidator.ValidateOtpCode(request.Code);
        var newPassword = AuthValidator.ValidateNewPassword(request.NewPassword, "newPassword");
        var now = Now();

        var user = await FindVerifiedUserAsync(email, phone, ct)
            ?? throw new AppException(400, "OTP_INVALID", "No active verification code. Please request a new code.");

        await EnsureEmailNotLockedAsync(OtpPurpose.ResetPassword, user.Email, now);
        await VerifyCodeAsync(OtpPurpose.ResetPassword, user.Email, code, pendingUser: null, now, ct);

        user.PasswordHash = passwordHasher.Hash(newPassword);
        user.UpdatedAt = now;
        // Đã chứng minh sở hữu email: bỏ luôn khóa đăng nhập do nhập sai (BR-05).
        user.FailedLoginCount = 0;
        user.LoginLockedUntil = null;
        await unitOfWork.SaveChangesAsync(ct);

        // BR-06: đặt lại mật khẩu thu hồi mọi refresh token.
        await refreshTokens.RevokeAllAsync(user.Id, now, ct);
        return new MessageResponse("Your password has been reset. Please sign in with your new password.");
    }

    public async Task<AuthResponse> ChangePasswordAsync(Guid userId, ChangePasswordRequest request, ClientInfo client, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(request.CurrentPassword))
            throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.")
            { Errors = new Dictionary<string, string[]> { ["currentPassword"] = ["Current password is required."] } };
        var newPassword = AuthValidator.ValidateNewPassword(request.NewPassword, "newPassword");
        var now = Now();

        var user = await users.GetByIdAsync(userId, ct)
            ?? throw new AppException(401, "UNAUTHORIZED", "Please sign in again.");
        if (user.Status == UserStatus.Locked) throw AccountLocked(user);

        if (!passwordHasher.Verify(user.PasswordHash, request.CurrentPassword))
            throw new AppException(400, "CURRENT_PASSWORD_INCORRECT", "Your current password is incorrect.");
        if (passwordHasher.Verify(user.PasswordHash, newPassword))
            throw new AppException(400, "PASSWORD_UNCHANGED", "Your new password must be different from your current password.");

        user.PasswordHash = passwordHasher.Hash(newPassword);
        user.UpdatedAt = now;

        // BR-06: thu hồi mọi phiên cũ, cấp phiên mới cho thiết bị đang dùng.
        await refreshTokens.RevokeAllAsync(user.Id, now, ct);
        return await IssueSessionAsync(user, client, now, "Your password has been changed. You have been signed out of other devices.", ct);
    }

    // ---------- Đổi email (FR-AUTH-08) ----------

    public async Task<OtpSentResponse> RequestEmailChangeAsync(Guid userId, ChangeEmailRequest request, ClientInfo client, CancellationToken ct)
    {
        var newEmail = AuthValidator.ValidateEmailOnly(request.NewEmail);
        if (string.IsNullOrEmpty(request.CurrentPassword))
            throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.")
            { Errors = new Dictionary<string, string[]> { ["currentPassword"] = ["Current password is required."] } };
        var now = Now();

        var user = await GetSignedInUserAsync(userId, ct);
        // Nhập lại mật khẩu: access token bị lộ cũng không đủ để chiếm tài khoản bằng cách đổi email.
        if (!passwordHasher.Verify(user.PasswordHash, request.CurrentPassword))
            throw new AppException(400, "CURRENT_PASSWORD_INCORRECT", "Your current password is incorrect.");
        await EnsureNewEmailAvailableAsync(user, newEmail, now, ct);

        var key = ChangeEmailKey(user.Id, newEmail);
        await EnsureEmailNotLockedAsync(OtpPurpose.ChangeEmail, key, now);
        var sentBefore = await EnsureCanSendAsync(OtpPurpose.ChangeEmail, key, pendingUser: null, client.IpAddress, now, ct);

        return await SendOtpAsync(OtpPurpose.ChangeEmail, key, newEmail, user, client, now, sentBefore, newEmail,
            $"A 6-digit confirmation code has been sent to {newEmail}.", ct);
    }

    public async Task<UserResponse> VerifyEmailChangeAsync(Guid userId, VerifyChangeEmailRequest request, CancellationToken ct)
    {
        var (newEmail, code) = AuthValidator.ValidateVerify(new VerifyOtpRequest(request.NewEmail, request.Code));
        var now = Now();

        var user = await GetSignedInUserAsync(userId, ct);
        var key = ChangeEmailKey(user.Id, newEmail);
        await EnsureEmailNotLockedAsync(OtpPurpose.ChangeEmail, key, now);
        await VerifyCodeAsync(OtpPurpose.ChangeEmail, key, code, pendingUser: null, now, ct);
        // Kiểm tra lại: email có thể đã được người khác đăng ký trong lúc chờ mã.
        await EnsureNewEmailAvailableAsync(user, newEmail, now, ct);

        user.Email = newEmail;
        user.UpdatedAt = now;
        await unitOfWork.SaveChangesAsync(ct);

        return new UserResponse(user.Id, user.Role, user.Email, user.FullName, user.Phone, user.Language, user.IsVerified);
    }

    private async Task EnsureNewEmailAvailableAsync(User user, string newEmail, DateTime now, CancellationToken ct)
    {
        if (string.Equals(newEmail, user.Email, StringComparison.OrdinalIgnoreCase))
            throw new AppException(400, "EMAIL_UNCHANGED", "The new email must be different from your current email.");
        if (await users.GetByEmailAsync(newEmail, ct) is not null)
            throw new AppException(409, "EMAIL_ALREADY_REGISTERED", "This email is already used by another account.");
        if (await users.IsRecentlyDeletedAsync(newEmail, null, now.AddHours(-_otp.DeletedAccountReuseHours), ct))
            throw new AppException(409, "ACCOUNT_RECENTLY_DELETED",
                "This email belonged to an account that was deleted recently. Please try again later.");
    }

    private async Task<User> GetSignedInUserAsync(Guid userId, CancellationToken ct)
    {
        var user = await users.GetByIdAsync(userId, ct) ?? throw new AppException(401, "UNAUTHORIZED", "Please sign in again.");
        if (user.Status == UserStatus.Locked) throw AccountLocked(user);
        return user;
    }

    /// <summary>Mã đổi email gắn với cả người dùng và email mới.</summary>
    private static string ChangeEmailKey(Guid userId, string newEmail) => $"{userId:N}:{newEmail}";

    // ---------- Dùng chung ----------

    private async Task<AuthResponse> IssueSessionAsync(User user, ClientInfo client, DateTime now, string message, CancellationToken ct,
        Guid? tokenId = null, RefreshToken? previous = null)
    {
        var tokens = tokenService.Issue(user, now);
        refreshTokens.Add(new RefreshToken
        {
            Id = tokenId ?? Guid.CreateVersion7(),
            UserId = user.Id,
            TokenHash = tokens.RefreshTokenHash,
            ExpiresAt = tokens.RefreshTokenExpiresAt,
            DeviceInfo = Truncate(client.DeviceInfo, 200) ?? previous?.DeviceInfo,
            CreatedByIp = client.IpAddress,
            // Xoay vòng token thì giữ token FCM của thiết bị.
            FcmToken = previous?.FcmToken,
            Platform = previous?.Platform,
            CreatedAt = now,
        });
        await unitOfWork.SaveChangesAsync(ct);

        return new AuthResponse(
            message,
            tokens.AccessToken,
            tokens.AccessTokenExpiresAt,
            tokens.RefreshToken,
            tokens.RefreshTokenExpiresAt,
            new UserResponse(user.Id, user.Role, user.Email, user.FullName, user.Phone, user.Language, user.IsVerified));
    }

    /// <summary>So mã OTP mới nhất; sai thì ném lỗi, đúng thì xóa mã (dùng một lần).</summary>
    private async Task VerifyCodeAsync(string purpose, string email, string code, User? pendingUser, DateTime now, CancellationToken ct)
    {
        var otp = await otpStore.GetAsync(purpose, email)
            ?? throw new AppException(400, "OTP_INVALID", "No active verification code. Please request a new code.");
        if (otp.FailedAttempts >= _otp.MaxFailedAttempts)
            throw new AppException(400, "OTP_ATTEMPTS_EXCEEDED", "Too many incorrect attempts for this code. Please request a new code.");
        if (now >= otp.ExpiresAt)
            throw new AppException(400, "OTP_EXPIRED", "This verification code has expired. Please request a new code.");

        // Tính lượt trước khi so mã: request song song cũng chỉ được thử tối đa 5 lần cho một mã.
        var attempt = await otpStore.IncrementAttemptsAsync(purpose, email);
        if (attempt == 0)
            throw new AppException(400, "OTP_INVALID", "No active verification code. Please request a new code.");
        if (attempt > _otp.MaxFailedAttempts)
            throw new AppException(400, "OTP_ATTEMPTS_EXCEEDED", "Too many incorrect attempts for this code. Please request a new code.");

        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(otp.Code), Encoding.ASCII.GetBytes(code)))
        {
            if (attempt >= _otp.MaxFailedAttempts)
            {
                var sent = await otpStore.CountSendsAsync(purpose, email, now.AddHours(-_otp.SendWindowHours));
                if (sent >= _otp.MaxSendsPerEmail)
                    await LockEmailAndThrowAsync(purpose, email, pendingUser, now, ct);

                throw new AppException(400, "OTP_ATTEMPTS_EXCEEDED",
                    "Incorrect verification code. This code can no longer be used; please request a new code.");
            }

            var left = _otp.MaxFailedAttempts - attempt;
            throw new AppException(400, "OTP_INCORRECT",
                $"Incorrect verification code. You have {left} attempt{(left == 1 ? "" : "s")} left.");
        }

        // Mã dùng một lần: request khác đã dùng mã này trước thì không dùng lần hai.
        if (!await otpStore.ConsumeAsync(purpose, email))
            throw new AppException(400, "OTP_INVALID", "No active verification code. Please request a new code.");
    }

    private async Task<User> GetPendingUserAsync(string email, CancellationToken ct)
    {
        var user = await users.GetByEmailAsync(email, ct)
            ?? throw new AppException(404, "REGISTRATION_NOT_FOUND",
                "No pending registration was found for this email. Please register again.");
        if (user.IsVerified)
            throw new AppException(409, "EMAIL_ALREADY_VERIFIED", "This email has already been verified. Please sign in.");
        return user;
    }

    private async Task<User?> FindVerifiedUserAsync(string? email, string? phone, CancellationToken ct)
    {
        var user = email is not null ? await users.GetByEmailAsync(email, ct) : await users.GetByPhoneAsync(phone!, ct);
        return user is { IsVerified: true } ? user : null;
    }

    private async Task EnsureEmailNotLockedAsync(string purpose, string email, DateTime now)
    {
        var lockedUntil = await otpStore.GetLockedUntilAsync(purpose, email);
        if (lockedUntil > now)
            throw EmailLocked(purpose, lockedUntil.Value - now);
    }

    /// <summary>Kiểm tra được gửi thêm một mã không; trả về số lần đã gửi trong cửa sổ 24 giờ.</summary>
    private async Task<int> EnsureCanSendAsync(string purpose, string email, User? pendingUser, string? ip, DateTime now, CancellationToken ct)
    {
        var latest = await otpStore.GetAsync(purpose, email);
        if (latest is not null)
        {
            var wait = latest.CreatedAt.AddSeconds(_otp.ResendCooldownSeconds) - now;
            if (wait > TimeSpan.Zero)
            {
                var seconds = (int)Math.Ceiling(wait.TotalSeconds);
                throw new AppException(429, "OTP_RESEND_TOO_SOON",
                    $"Please wait {seconds} second{(seconds == 1 ? "" : "s")} before requesting a new code.") { RetryAfterSeconds = seconds };
            }
        }

        var windowStart = now.AddHours(-_otp.SendWindowHours);
        var sent = await otpStore.CountSendsAsync(purpose, email, windowStart);
        if (sent >= _otp.MaxSendsPerEmail)
            await LockEmailAndThrowAsync(purpose, email, pendingUser, now, ct);

        if (ip is not null && await otpStore.CountIpSendsAsync(ip, windowStart) >= _otp.MaxSendsPerIp)
            throw new AppException(429, "OTP_IP_LIMIT_REACHED",
                "Too many verification codes have been requested from your network. Please try again later.")
            { RetryAfterSeconds = _otp.SendWindowHours * 3600 };

        return sent;
    }

    /// <summary>Gửi đủ 5 lần mà chưa xác minh: khóa email 24 giờ; khi đăng ký thì xóa bản ghi chưa xác minh (BR-03).</summary>
    private async Task LockEmailAndThrowAsync(string purpose, string email, User? pendingUser, DateTime now, CancellationToken ct)
    {
        await otpStore.LockAsync(purpose, email, now.AddHours(_otp.LockHours));
        if (pendingUser is { IsVerified: false })
        {
            users.Remove(pendingUser);
            await unitOfWork.SaveChangesAsync(ct);
        }

        throw EmailLocked(purpose, TimeSpan.FromHours(_otp.LockHours));
    }

    /// <param name="otpKey">Khóa lưu mã trên Redis (email, hoặc "userId:emailMới" khi đổi email).</param>
    /// <param name="toEmail">Địa chỉ nhận mã.</param>
    private async Task<OtpSentResponse> SendOtpAsync(string purpose, string otpKey, string toEmail, User user, ClientInfo client,
        DateTime now, int sentBefore, string displayEmail, string message, CancellationToken ct)
    {
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        var expiresAt = now.AddSeconds(_otp.ValiditySeconds);
        var sendId = await otpStore.SaveAsync(purpose, otpKey, client.IpAddress, code, now, expiresAt);

        var stopwatch = Stopwatch.StartNew();
        try
        {
            await emailSender.SendAsync(OtpEmailTemplate.Build(toEmail, user.FullName, code, _otp.ValiditySeconds, purpose), ct);
            LogEmail(user, client, now, stopwatch, error: null);
            await unitOfWork.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Không gửi được thì bỏ lần gửi này để không bị tính vào giới hạn.
            await otpStore.UndoSendAsync(purpose, otpKey, client.IpAddress, sendId);
            LogEmail(user, client, now, stopwatch, error: ex.GetType().Name);
            await unitOfWork.SaveChangesAsync(CancellationToken.None);
            throw new AppException(503, "EMAIL_SEND_FAILED", "We couldn't send the verification code. Please try again in a moment.");
        }

        return new OtpSentResponse(
            message,
            displayEmail,
            expiresAt,
            now.AddSeconds(_otp.ResendCooldownSeconds),
            Math.Max(0, _otp.MaxSendsPerEmail - sentBefore - 1));
    }

    /// <summary>NFR-12: đếm số email gửi qua SMTP mỗi ngày.</summary>
    private void LogEmail(User user, ClientInfo client, DateTime now, Stopwatch stopwatch, string? error) =>
        externalLogs.Add(new ExternalLog
        {
            Provider = ExternalProvider.Smtp,
            UserId = user.Id,
            IpAddress = client.IpAddress,
            LatencyMs = (int)stopwatch.ElapsedMilliseconds,
            Success = error is null,
            ErrorCode = Truncate(error, 100),
            CountedTowardQuota = error is null,
            CreatedAt = now,
        });

    private AppException EmailLocked(string purpose, TimeSpan remaining) =>
        new(429, "EMAIL_LOCKED", purpose switch
        {
            OtpPurpose.ResetPassword => $"Too many verification attempts. Password reset for this account is locked for {_otp.LockHours} hours.",
            OtpPurpose.ChangeEmail => $"Too many verification attempts. Changing to this email is locked for {_otp.LockHours} hours.",
            _ => $"Too many verification attempts. This email is locked for {_otp.LockHours} hours; please register again later.",
        })
        { RetryAfterSeconds = Seconds(remaining) };

    private AppException LoginLocked(TimeSpan remaining)
    {
        var minutes = Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes));
        return new AppException(429, "LOGIN_LOCKED",
            $"Too many failed sign-in attempts. Please try again in {minutes} minute{(minutes == 1 ? "" : "s")}.")
        { RetryAfterSeconds = Seconds(remaining) };
    }

    private static AppException InvalidCredentials() =>
        new(401, "INVALID_CREDENTIALS", "Incorrect email, phone number or password.");

    private static AppException SessionRevoked() =>
        new(401, "SESSION_REVOKED", "This session is no longer valid. Please sign in again.");

    /// <summary>BR-07, BR-82: tài khoản bị Admin khóa không đăng nhập được và thấy lý do.</summary>
    private static AppException AccountLocked(User user) =>
        new(403, "ACCOUNT_LOCKED", $"Your account has been locked. Reason: {user.LockReason}");

    private static string RequireRefreshToken(RefreshTokenRequest request) =>
        string.IsNullOrWhiteSpace(request.RefreshToken)
            ? throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.")
            { Errors = new Dictionary<string, string[]> { ["refreshToken"] = ["Refresh token is required."] } }
            : request.RefreshToken.Trim();

    /// <summary>Che email: "nguyenvan@gmail.com" thành "n*******n@gmail.com".</summary>
    private static string MaskEmail(string email)
    {
        var at = email.IndexOf('@');
        var local = email[..at];
        var hidden = local.Length <= 2 ? local[..1] + "*" : local[0] + new string('*', local.Length - 2) + local[^1];
        return hidden + email[at..];
    }

    private static int Seconds(TimeSpan span) => Math.Max(1, (int)Math.Ceiling(span.TotalSeconds));

    private DateTime Now() => timeProvider.GetUtcNow().UtcDateTime;

    private static string? Truncate(string? value, int max) => value is null || value.Length <= max ? value : value[..max];
}
