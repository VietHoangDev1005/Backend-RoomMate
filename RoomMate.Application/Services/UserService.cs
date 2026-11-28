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

/// <summary>Hồ sơ (FR-AUTH-06), tài khoản nhận tiền (FR-AUTH-07) và xóa tài khoản (FR-AUTH-09, BR-08).</summary>
public sealed class UserService(
    IUserRepository users,
    ICampusRepository campuses,
    IRefreshTokenRepository refreshTokens,
    IUnitOfWork unitOfWork,
    IPasswordHashService passwordHasher,
    IOptions<OtpSettings> otpOptions,
    TimeProvider timeProvider) : IUserService
{
    /// <summary>BR-08: tên hiển thị của tài khoản đã xóa.</summary>
    public const string DeletedUserName = "Deleted user";

    public async Task<ProfileResponse> GetProfileAsync(Guid userId, CancellationToken ct) =>
        await ToProfileAsync(await GetActiveUserAsync(userId, ct), ct);

    public async Task<ProfileResponse> UpdateProfileAsync(Guid userId, UpdateProfileRequest request, CancellationToken ct)
    {
        var user = await GetActiveUserAsync(userId, ct);
        var now = Now();
        var input = UserValidator.ValidateProfile(request, user.Role, DateOnly.FromDateTime(now));

        if (input.Phone is not null && input.Phone != user.Phone)
        {
            if (await users.IsPhoneTakenAsync(input.Phone, user.Id, ct))
                throw new AppException(409, "PHONE_ALREADY_REGISTERED", "This phone number is already registered.");
            if (await users.IsRecentlyDeletedAsync("", input.Phone, now.AddHours(-otpOptions.Value.DeletedAccountReuseHours), ct))
                throw new AppException(409, "ACCOUNT_RECENTLY_DELETED",
                    "This phone number belonged to an account that was deleted recently. Please try again later.");
        }

        // BR-83: chỉ chọn được cơ sở trường chưa bị ẩn; giữ nguyên cơ sở cũ dù sau đó bị ẩn.
        if (input.CampusId is not null && input.CampusId != user.CampusId && await campuses.GetVisibleAsync(input.CampusId.Value, ct) is null)
            throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.")
            { Errors = new Dictionary<string, string[]> { ["campusId"] = ["The selected campus does not exist."] } };

        user.FullName = input.FullName;
        user.Phone = input.Phone;
        user.AvatarUrl = input.AvatarUrl;
        user.Gender = input.Gender;
        user.DateOfBirth = input.DateOfBirth;
        user.Language = input.Language;
        user.CampusId = input.CampusId;
        user.UpdatedAt = now;
        await unitOfWork.SaveChangesAsync(ct);

        return await ToProfileAsync(user, ct);
    }

    public async Task<PayoutAccountResponse?> GetPayoutAccountAsync(Guid userId, CancellationToken ct)
    {
        var user = await GetActiveUserAsync(userId, ct);
        return user.BankBin is null ? null : new PayoutAccountResponse(user.BankBin, user.BankName!, user.BankAccountNumber!, user.BankAccountName!);
    }

    public async Task<PayoutAccountResponse> SavePayoutAccountAsync(Guid userId, PayoutAccountRequest request, CancellationToken ct)
    {
        var user = await GetActiveUserAsync(userId, ct);
        var input = UserValidator.ValidatePayoutAccount(request);

        user.BankBin = input.BankBin;
        user.BankName = input.BankName;
        user.BankAccountNumber = input.AccountNumber;
        user.BankAccountName = input.AccountName;
        user.UpdatedAt = Now();
        await unitOfWork.SaveChangesAsync(ct);

        return new PayoutAccountResponse(input.BankBin, input.BankName, input.AccountNumber, input.AccountName);
    }

    public async Task DeletePayoutAccountAsync(Guid userId, CancellationToken ct)
    {
        var user = await GetActiveUserAsync(userId, ct);
        user.BankBin = user.BankName = user.BankAccountNumber = user.BankAccountName = null;
        user.UpdatedAt = Now();
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task DeleteAccountAsync(Guid userId, DeleteAccountRequest request, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(request.Password))
            throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.")
            { Errors = new Dictionary<string, string[]> { ["password"] = ["Password is required."] } };

        var user = await GetActiveUserAsync(userId, ct);
        if (user.Role == UserRole.Admin)
            throw new AppException(403, "ADMIN_CANNOT_BE_DELETED", "Administrator accounts cannot be deleted from the app.");
        if (!passwordHasher.Verify(user.PasswordHash, request.Password))
            throw new AppException(400, "PASSWORD_INCORRECT", "Your password is incorrect.");

        // BR-08: không xóa được khi đang thuộc lượt thuê đang hoạt động hoặc còn số dư chia tiền khác 0.
        if (await users.HasActiveTenancyAsync(user.Id, ct))
            throw new AppException(409, "ACTIVE_TENANCY",
                "You can't delete your account while you are part of an active tenancy. Leave or end the tenancy first.");
        if (await users.HasOutstandingBalanceAsync(user.Id, ct))
            throw new AppException(409, "OUTSTANDING_BALANCE",
                "You can't delete your account while you have an unsettled shared-expense balance.");

        // Xóa mềm: hồ sơ bị ẩn, tên thành "Deleted user", hóa đơn và chi tiêu vẫn giữ. Email và số điện thoại vẫn lưu
        // để chặn đăng ký lại trong 24 giờ (BR-08); sau đó unique index (deleted_at IS NULL) cho dùng lại.
        var now = Now();
        user.DeletedAt = now;
        user.FullName = DeletedUserName;
        user.AvatarUrl = null;
        user.Gender = null;
        user.DateOfBirth = null;
        user.CampusId = null;
        user.BankBin = user.BankName = user.BankAccountNumber = user.BankAccountName = null;
        user.UpdatedAt = now;
        await unitOfWork.SaveChangesAsync(ct);

        await users.DeactivateRoommateProfileAsync(user.Id, now, ct);
        await refreshTokens.RevokeAllAsync(user.Id, now, ct);
    }

    private async Task<User> GetActiveUserAsync(Guid userId, CancellationToken ct)
    {
        var user = await users.GetByIdAsync(userId, ct)
            ?? throw new AppException(401, "UNAUTHORIZED", "Please sign in again.");
        if (user.Status == UserStatus.Locked)
            throw new AppException(403, "ACCOUNT_LOCKED", $"Your account has been locked. Reason: {user.LockReason}");
        return user;
    }

    private async Task<ProfileResponse> ToProfileAsync(User user, CancellationToken ct)
    {
        var campus = user.CampusId is { } id ? await campuses.GetAsync(id, ct) : null;
        return new ProfileResponse(
            user.Id, user.Role, user.Email, user.FullName, user.Phone, user.AvatarUrl, user.Gender, user.DateOfBirth, user.Language,
            campus is null ? null : new CampusSummary(campus.Id, campus.Name, campus.SchoolName, campus.SchoolShortName),
            user.BankBin is not null,
            user.CreatedAt);
    }

    private DateTime Now() => timeProvider.GetUtcNow().UtcDateTime;
}
