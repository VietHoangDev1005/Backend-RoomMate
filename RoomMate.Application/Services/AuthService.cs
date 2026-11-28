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
/// Đăng ký bằng email + OTP (FR-AUTH-01, BR-01 đến BR-05, BR-08, BR-09). OTP lưu trên Redis (IOtpStore).
/// Quy tắc OTP: mã 6 số hiệu lực 1 phút, chỉ mã mới nhất dùng được; mỗi mã sai 5 lần thì hết hiệu lực;
/// gửi lại cách nhau 60 giây; mỗi email và mỗi IP gửi tối đa 5 lần trong 24 giờ; gửi đủ 5 lần mà chưa xác minh
/// thì khóa email 24 giờ và xóa bản ghi đăng ký chưa xác minh.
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
    IOptions<OtpSettings> otpOptions,
    TimeProvider timeProvider) : IAuthService
{
    private const string Purpose = OtpPurpose.Register;
    private readonly OtpSettings _otp = otpOptions.Value;

    public async Task<OtpSentResponse> RegisterAsync(RegisterRequest request, ClientInfo client, CancellationToken ct)
    {
        var input = AuthValidator.ValidateRegister(request);
        var now = Now();

        await EnsureEmailNotLockedAsync(input.Email, now);

        if (await users.IsRecentlyDeletedAsync(input.Email, input.Phone, now.AddHours(-_otp.DeletedAccountReuseHours), ct))
            throw new AppException(409, "ACCOUNT_RECENTLY_DELETED",
                $"This email or phone number belonged to an account that was deleted less than {_otp.DeletedAccountReuseHours} hours ago. Please try again later.");

        var existing = await users.GetByEmailAsync(input.Email, ct);
        if (existing is { IsVerified: true })
            throw new AppException(409, "EMAIL_ALREADY_REGISTERED", "This email is already registered. Please sign in instead.");

        if (input.Phone is not null && await users.IsPhoneTakenAsync(input.Phone, existing?.Id, ct))
            throw new AppException(409, "PHONE_ALREADY_REGISTERED", "This phone number is already registered.");

        var sentBefore = await EnsureCanSendAsync(input.Email, existing, client.IpAddress, now, ct);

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

        return await SendOtpAsync(user, client, now, sentBefore,
            "Registration received. A 6-digit verification code has been sent to your email.", ct);
    }

    public async Task<OtpSentResponse> ResendRegisterOtpAsync(ResendOtpRequest request, ClientInfo client, CancellationToken ct)
    {
        var email = AuthValidator.ValidateEmailOnly(request.Email);
        var now = Now();

        await EnsureEmailNotLockedAsync(email, now);
        var user = await GetPendingUserAsync(email, ct);
        var sentBefore = await EnsureCanSendAsync(email, user, client.IpAddress, now, ct);

        return await SendOtpAsync(user, client, now, sentBefore, "A new 6-digit verification code has been sent to your email.", ct);
    }

    public async Task<AuthResponse> VerifyRegisterOtpAsync(VerifyOtpRequest request, ClientInfo client, CancellationToken ct)
    {
        var (email, code) = AuthValidator.ValidateVerify(request);
        var now = Now();

        await EnsureEmailNotLockedAsync(email, now);
        var user = await GetPendingUserAsync(email, ct);

        // Chỉ mã mới nhất có hiệu lực (BR-03).
        var otp = await otpStore.GetAsync(Purpose, email)
            ?? throw new AppException(400, "OTP_INVALID", "No active verification code. Please request a new code.");
        if (otp.FailedAttempts >= _otp.MaxFailedAttempts)
            throw new AppException(400, "OTP_ATTEMPTS_EXCEEDED", "Too many incorrect attempts for this code. Please request a new code.");
        if (now >= otp.ExpiresAt)
            throw new AppException(400, "OTP_EXPIRED", "This verification code has expired. Please request a new code.");

        // Tính lượt trước khi so mã: request song song cũng chỉ được thử tối đa 5 lần cho một mã.
        var attempt = await otpStore.IncrementAttemptsAsync(Purpose, email);
        if (attempt == 0)
            throw new AppException(400, "OTP_INVALID", "No active verification code. Please request a new code.");
        if (attempt > _otp.MaxFailedAttempts)
            throw new AppException(400, "OTP_ATTEMPTS_EXCEEDED", "Too many incorrect attempts for this code. Please request a new code.");

        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(otp.Code), Encoding.ASCII.GetBytes(code)))
        {
            if (attempt >= _otp.MaxFailedAttempts)
            {
                var sent = await otpStore.CountSendsAsync(Purpose, email, now.AddHours(-_otp.SendWindowHours));
                if (sent >= _otp.MaxSendsPerEmail)
                    await LockEmailAndThrowAsync(email, user, now, ct);

                throw new AppException(400, "OTP_ATTEMPTS_EXCEEDED",
                    "Incorrect verification code. This code can no longer be used; please request a new code.");
            }

            var left = _otp.MaxFailedAttempts - attempt;
            throw new AppException(400, "OTP_INCORRECT",
                $"Incorrect verification code. You have {left} attempt{(left == 1 ? "" : "s")} left.");
        }

        // Mã dùng một lần: request khác đã dùng mã này trước thì không xác minh lần hai.
        if (!await otpStore.ConsumeAsync(Purpose, email))
            throw new AppException(400, "OTP_INVALID", "No active verification code. Please request a new code.");

        user.IsVerified = true;
        user.VerifiedAt = now;
        user.LastLoginAt = now;
        user.UpdatedAt = now;

        // Kích hoạt xong thì đăng nhập luôn (mục 3 của SRS).
        var tokens = tokenService.Issue(user, now);
        refreshTokens.Add(new RefreshToken
        {
            Id = Guid.CreateVersion7(),
            UserId = user.Id,
            TokenHash = tokens.RefreshTokenHash,
            ExpiresAt = tokens.RefreshTokenExpiresAt,
            DeviceInfo = Truncate(client.DeviceInfo, 200),
            CreatedByIp = client.IpAddress,
            CreatedAt = now,
        });
        await unitOfWork.SaveChangesAsync(ct);

        return new AuthResponse(
            "Your email has been verified. Welcome to RoomMate!",
            tokens.AccessToken,
            tokens.AccessTokenExpiresAt,
            tokens.RefreshToken,
            tokens.RefreshTokenExpiresAt,
            new UserResponse(user.Id, user.Role, user.Email, user.FullName, user.Phone, user.Language, user.IsVerified));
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

    private async Task EnsureEmailNotLockedAsync(string email, DateTime now)
    {
        var lockedUntil = await otpStore.GetLockedUntilAsync(Purpose, email);
        if (lockedUntil > now)
            throw EmailLocked(lockedUntil.Value - now);
    }

    /// <summary>Kiểm tra được gửi thêm một mã không; trả về số lần đã gửi trong cửa sổ 24 giờ.</summary>
    private async Task<int> EnsureCanSendAsync(string email, User? pendingUser, string? ip, DateTime now, CancellationToken ct)
    {
        var latest = await otpStore.GetAsync(Purpose, email);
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
        var sent = await otpStore.CountSendsAsync(Purpose, email, windowStart);
        if (sent >= _otp.MaxSendsPerEmail)
            await LockEmailAndThrowAsync(email, pendingUser, now, ct);

        if (ip is not null && await otpStore.CountIpSendsAsync(ip, windowStart) >= _otp.MaxSendsPerIp)
            throw new AppException(429, "OTP_IP_LIMIT_REACHED",
                "Too many verification codes have been requested from your network. Please try again later.")
            { RetryAfterSeconds = _otp.SendWindowHours * 3600 };

        return sent;
    }

    /// <summary>Gửi đủ 5 lần mà chưa xác minh: khóa email 24 giờ và xóa bản ghi đăng ký chưa xác minh (BR-03).</summary>
    private async Task LockEmailAndThrowAsync(string email, User? pendingUser, DateTime now, CancellationToken ct)
    {
        await otpStore.LockAsync(Purpose, email, now.AddHours(_otp.LockHours));
        if (pendingUser is { IsVerified: false })
        {
            users.Remove(pendingUser);
            await unitOfWork.SaveChangesAsync(ct);
        }

        throw EmailLocked(TimeSpan.FromHours(_otp.LockHours));
    }

    private AppException EmailLocked(TimeSpan remaining)
    {
        var seconds = Math.Max(1, (int)Math.Ceiling(remaining.TotalSeconds));
        return new AppException(429, "EMAIL_LOCKED",
            $"Too many verification attempts. This email is locked for {_otp.LockHours} hours; please register again later.")
        { RetryAfterSeconds = seconds };
    }

    private async Task<OtpSentResponse> SendOtpAsync(User user, ClientInfo client, DateTime now, int sentBefore, string message, CancellationToken ct)
    {
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        var expiresAt = now.AddSeconds(_otp.ValiditySeconds);
        var sendId = await otpStore.SaveAsync(Purpose, user.Email, client.IpAddress, code, now, expiresAt);

        var stopwatch = Stopwatch.StartNew();
        try
        {
            await emailSender.SendAsync(OtpEmailTemplate.Build(user.Email, user.FullName, code, _otp.ValiditySeconds), ct);
            LogEmail(user, client, now, stopwatch, error: null);
            await unitOfWork.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Không gửi được thì bỏ lần gửi này để không bị tính vào giới hạn.
            await otpStore.UndoSendAsync(Purpose, user.Email, client.IpAddress, sendId);
            LogEmail(user, client, now, stopwatch, error: ex.GetType().Name);
            await unitOfWork.SaveChangesAsync(CancellationToken.None);
            throw new AppException(503, "EMAIL_SEND_FAILED", "We couldn't send the verification code. Please try again in a moment.");
        }

        return new OtpSentResponse(
            message,
            user.Email,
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

    private DateTime Now() => timeProvider.GetUtcNow().UtcDateTime;

    private static string? Truncate(string? value, int max) => value is null || value.Length <= max ? value : value[..max];
}
