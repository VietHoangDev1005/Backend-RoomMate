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

/// <summary>FR-ADM-02, NFR-12, FR-ADM-08.</summary>
public sealed class AdminDashboardService(IAdminRepository admin, IOptions<QuotaSettings> quotaOptions, TimeProvider timeProvider)
    : IAdminDashboardService
{
    public const int AuditPageSize = 50;

    public async Task<DashboardResponse> GetAsync(CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var byRole = await admin.CountUsersByRoleAsync(ct);
        foreach (var role in new[] { UserRole.Tenant, UserRole.Landlord, UserRole.Staff, UserRole.Admin }) byRole.TryAdd(role, 0);
        var byApproval = await admin.CountRoomsByApprovalAsync(ct);
        var (reports, targets) = await admin.CountOpenReportsAsync(ct);

        // Hạn mức tính theo ngày giờ Việt Nam (UTC+7), cùng cách tính ngày với phần còn lại của hệ thống.
        var todayStart = now.AddHours(7).Date.AddHours(-7);
        var calls = await admin.CountExternalCallsSinceAsync(todayStart, ct);
        var q = quotaOptions.Value;
        var quotas = new[] { (ExternalProvider.Gemini, q.Gemini), (ExternalProvider.OpenRouteService, q.OpenRouteService), (ExternalProvider.Smtp, q.Smtp) }
            .Select(x =>
            {
                var used = calls.GetValueOrDefault(x.Item1);
                var percent = x.Item2 > 0 ? used * 100 / x.Item2 : 0;
                return new QuotaUsage(x.Item1, used, x.Item2, percent, percent >= q.WarningPercent);
            }).ToList();

        return new DashboardResponse(
            byRole,
            await admin.CountUsersCreatedSinceAsync(now.AddDays(-7), ct),
            await admin.CountUsersCreatedSinceAsync(now.AddDays(-30), ct),
            byApproval,
            await admin.CountRoomsByStatusAsync(ct),
            byApproval.GetValueOrDefault(ApprovalStatus.PendingReview),
            reports,
            targets,
            quotas);
    }

    public async Task<PagedResponse<AuditLogResponse>> GetAuditLogsAsync(AuditLogFilter filter, int page, CancellationToken ct)
    {
        page = Math.Max(1, page);
        var (logs, total) = await admin.GetAuditLogsAsync(filter, page, AuditPageSize, ct);
        return new PagedResponse<AuditLogResponse>(logs.Select(l => new AuditLogResponse(
            l.Id, ChatService.Person(l.Actor), l.Actor.Role, l.Action, l.TargetType, l.TargetId, l.Reason, l.CreatedAt)).ToList(),
            page, AuditPageSize, total);
    }
}

/// <summary>FR-ADM-06, BR-07, BR-81, BR-82.</summary>
public sealed class AdminUserService(
    IAdminRepository admin,
    IUserRepository users,
    IAuditLogRepository audit,
    INotificationService notifications,
    IPasswordHashService passwordHasher,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : IAdminUserService
{
    public const int PageSize = 20;

    private static readonly string[] Roles = [UserRole.Tenant, UserRole.Landlord, UserRole.Staff, UserRole.Admin];
    private static readonly string[] Statuses = [UserStatus.Active, UserStatus.Locked];

    public async Task<PagedResponse<AdminUserResponse>> SearchAsync(string? query, string? role, string? status, int page, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        var r = Pick(Roles, role, "role", errors);
        var s = Pick(Statuses, status, "status", errors);
        var q = string.IsNullOrWhiteSpace(query) ? null : query.Trim();
        if (q is { Length: > 100 }) errors["q"] = ["Search text must not exceed 100 characters."];
        if (errors.Count > 0) throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.") { Errors = errors };

        page = Math.Max(1, page);
        var (items, total) = await admin.SearchUsersAsync(new UserFilter(q, AuthValidator.NormalizeVietnamesePhone(q), r, s), page, PageSize, ct);
        return new PagedResponse<AdminUserResponse>(items.Select(ToResponse).ToList(), page, PageSize, total);
    }

    public async Task<AdminUserDetailResponse> GetAsync(Guid userId, CancellationToken ct)
    {
        var user = await FindAsync(userId, ct);
        var rooms = user.Role == UserRole.Landlord ? await admin.GetLandlordRoomsAsync(user.Id, ct) : [];
        return new AdminUserDetailResponse(
            ToResponse(user),
            rooms.Select(x => new AdminUserRoom(x.Id, x.Title, x.ApprovalStatus, x.Status, x.UpdatedAt)).ToList(),
            await admin.CountOpenReportsAsync(ReportTargetType.User, user.Id.ToString(), ct));
    }

    public async Task<AdminUserResponse> LockAsync(Guid actorId, bool actorIsAdmin, Guid userId, LockUserRequest request, CancellationToken ct)
    {
        var reason = AdminValidator.ValidateReason(request.Reason);
        var user = await FindAsync(userId, ct);
        EnsureCanManage(actorId, actorIsAdmin, user);
        if (user.Status == UserStatus.Locked) throw new AppException(409, "USER_ALREADY_LOCKED", "This account is already locked.");

        var now = Now();
        user.Status = UserStatus.Locked;
        user.LockReason = reason;
        user.LockedAt = now;
        user.UpdatedAt = now;
        Log(actorId, AuditAction.LockUser, user.Id, reason);
        await unitOfWork.SaveChangesAsync(ct);
        // BR-07: từ giờ không đăng nhập và không làm mới phiên được (AuthService kiểm tra trạng thái), mọi chức năng từ chối
        // tài khoản bị khóa; tin của chủ trọ tự ngừng hiển thị vì tìm kiếm chỉ lấy chủ trọ đang hoạt động. Phiên không bị
        // thu hồi để thông báo đẩy BR-82 còn tìm được thiết bị của người bị khóa.
        await notifications.PushOnlyAsync(user.Id, NotificationType.AccountLocked,
            new Dictionary<string, string> { ["reason"] = reason }, new Dictionary<string, string>(), ct);
        return ToResponse(user);
    }

    public async Task<AdminUserResponse> UnlockAsync(Guid actorId, bool actorIsAdmin, Guid userId, CancellationToken ct)
    {
        var user = await FindAsync(userId, ct);
        EnsureCanManage(actorId, actorIsAdmin, user);
        if (user.Status != UserStatus.Locked) throw new AppException(409, "USER_NOT_LOCKED", "This account is not locked.");

        user.Status = UserStatus.Active;
        user.LockReason = null;
        user.LockedAt = null;
        user.UpdatedAt = Now();
        Log(actorId, AuditAction.UnlockUser, user.Id, null);
        await unitOfWork.SaveChangesAsync(ct);
        return ToResponse(user);
    }

    public async Task<AdminUserResponse> CreateStaffAsync(Guid adminId, CreateStaffRequest request, CancellationToken ct)
    {
        // Cùng quy tắc email, mật khẩu, họ tên, số điện thoại như đăng ký; vai trò đặt là Staff sau khi kiểm tra.
        var input = AuthValidator.ValidateRegister(new RegisterRequest(
            UserRole.Tenant, request.Email, request.Password, request.FullName, request.Phone, true));
        if (await users.GetByEmailAsync(input.Email, ct) is not null)
            throw new AppException(409, "EMAIL_ALREADY_REGISTERED", "This email is already registered.");
        if (input.Phone is not null && await users.IsPhoneTakenAsync(input.Phone, null, ct))
            throw new AppException(409, "PHONE_ALREADY_REGISTERED", "This phone number is already registered.");

        var now = Now();
        var staff = new User
        {
            Id = Guid.CreateVersion7(), Role = UserRole.Staff, Email = input.Email, Phone = input.Phone,
            PasswordHash = passwordHasher.Hash(input.Password), FullName = input.FullName,
            TermsAcceptedAt = now, IsVerified = true, VerifiedAt = now, Status = UserStatus.Active, CreatedAt = now, UpdatedAt = now,
        };
        users.Add(staff);
        Log(adminId, AuditAction.CreateStaff, staff.Id, null);
        await unitOfWork.SaveChangesAsync(ct);
        return ToResponse(staff);
    }

    /// <summary>Không tự khóa mình, không khóa Admin; Staff chỉ quản lý Người thuê và Chủ trọ.</summary>
    private static void EnsureCanManage(Guid actorId, bool actorIsAdmin, User user)
    {
        if (user.Id == actorId || user.Role == UserRole.Admin || (user.Role == UserRole.Staff && !actorIsAdmin))
            throw new AppException(403, "USER_PROTECTED", "You cannot lock or unlock this account.");
    }

    private async Task<User> FindAsync(Guid userId, CancellationToken ct) =>
        await admin.GetUserAsync(userId, ct) ?? throw new AppException(404, "USER_NOT_FOUND", "User not found.");

    private static string? Pick(string[] allowed, string? value, string field, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var match = allowed.FirstOrDefault(a => string.Equals(a, value.Trim(), StringComparison.OrdinalIgnoreCase));
        if (match is null) errors[field] = [$"{char.ToUpperInvariant(field[0]) + field[1..]} must be one of: {string.Join(", ", allowed)}."];
        return match;
    }

    private void Log(Guid actorId, string action, Guid userId, string? reason) => audit.Add(new AuditLog
    {
        ActorId = actorId, Action = action, TargetType = AuditTarget.User, TargetId = userId.ToString(), Reason = reason, CreatedAt = Now(),
    });

    private DateTime Now() => timeProvider.GetUtcNow().UtcDateTime;

    public static AdminUserResponse ToResponse(User u) => new(
        u.Id, u.Role, u.Email, u.Phone, u.FullName, u.AvatarUrl, u.Status, u.LockReason, u.LockedAt, u.IsVerified, u.LastLoginAt, u.CreatedAt);
}

/// <summary>FR-ADM-05, BR-36, BR-81, BR-82.</summary>
public sealed class AdminReportService(
    IAdminRepository admin,
    IAdminReviewService roomReview,
    IReviewService reviews,
    IAdminUserService adminUsers,
    IAuditLogRepository audit,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : IAdminReportService
{
    public const int PageSize = 20;
    public const int MaxNote = 500;

    private static readonly string[] Types =
        [ReportTargetType.Room, ReportTargetType.User, ReportTargetType.Review, ReportTargetType.Message, ReportTargetType.RoommateProfile, ReportTargetType.Conversation];

    /// <summary>
    /// Hành động hợp lệ theo loại đối tượng. Hội thoại chỉ bỏ qua: Admin đọc rồi xử lý tin nhắn hoặc người dùng cụ thể.
    /// Hồ sơ ở ghép (target_id = user_id chủ hồ sơ): HideContent tạm ẩn, None bỏ qua và gỡ tạm ẩn (BR-36), LockUser khóa chủ hồ sơ.
    /// </summary>
    private static readonly Dictionary<string, string[]> Actions = new()
    {
        [ReportTargetType.Room] = [ReportAction.None, ReportAction.HideContent, ReportAction.LockUser],
        [ReportTargetType.Review] = [ReportAction.None, ReportAction.HideContent, ReportAction.LockUser],
        [ReportTargetType.Message] = [ReportAction.None, ReportAction.HideContent, ReportAction.LockUser],
        [ReportTargetType.User] = [ReportAction.None, ReportAction.LockUser],
        [ReportTargetType.Conversation] = [ReportAction.None],
        [ReportTargetType.RoommateProfile] = [ReportAction.None, ReportAction.HideContent, ReportAction.LockUser],
    };

    public async Task<PagedResponse<ReportGroupResponse>> GetOpenAsync(string? targetType, int page, CancellationToken ct)
    {
        var type = string.IsNullOrWhiteSpace(targetType) ? null : ParseType(targetType);
        page = Math.Max(1, page);
        var (groups, total) = await admin.GetOpenReportGroupsAsync(type, page, PageSize, ct);
        var items = new List<ReportGroupResponse>();
        // shortcut: mỗi dòng một truy vấn lấy tóm tắt đối tượng (tối đa 20 mỗi trang); gộp theo loại nếu trang chậm.
        foreach (var g in groups)
            items.Add(new ReportGroupResponse(await SummaryAsync(g.TargetType, g.TargetId, ct), g.OpenCount, g.Reasons, g.FirstAt, g.LastAt));
        return new PagedResponse<ReportGroupResponse>(items, page, PageSize, total);
    }

    public async Task<ReportDetailResponse> GetAsync(string targetType, string targetId, CancellationToken ct)
    {
        var type = ParseType(targetType);
        var reports = await admin.GetReportsAsync(type, targetId, ct);
        if (reports.Count == 0) throw new AppException(404, "REPORT_TARGET_NOT_FOUND", "No reports were found for this item.");
        return new ReportDetailResponse(await SummaryAsync(type, targetId, ct), reports.Select(r => new ReportItemResponse(
            r.Id, ChatService.Person(r.Reporter), r.Reason, r.Description, r.Status, r.Action, r.HandlerNote,
            r.HandledBy is null ? null : ChatService.Person(r.HandledBy), r.HandledAt, r.CreatedAt)).ToList());
    }

    public async Task<ResolveReportResult> ResolveAsync(
        Guid actorId, bool actorIsAdmin, string targetType, string targetId, ResolveReportRequest request, CancellationToken ct)
    {
        var type = ParseType(targetType);
        var (action, note) = Validate(type, request);
        var open = await admin.GetOpenReportsTrackedAsync(type, targetId, ct);
        if (open.Count == 0) throw new AppException(404, "NO_OPEN_REPORTS", "There are no open reports for this item.");

        // Đóng báo cáo trước; hành động bên dưới lưu cùng lần (các service dùng chung DbContext) nên lỗi thì không đóng gì.
        var now = Now();
        var status = action == ReportAction.None ? ReportStatus.Dismissed : ReportStatus.ActionTaken;
        foreach (var r in open)
        {
            r.Status = status;
            r.Action = action;
            r.HandledById = actorId;
            r.HandledAt = now;
            r.HandlerNote = note;
            r.UpdatedAt = now;
        }
        audit.Add(new AuditLog
        {
            ActorId = actorId, Action = AuditAction.ResolveReport, TargetType = AuditTarget.Report, TargetId = $"{type}:{targetId}",
            Reason = note is null ? action : $"{action}: {note}", CreatedAt = now,
        });

        switch (action)
        {
            case ReportAction.HideContent:
                await HideAsync(actorId, type, targetId, note!, now, ct);
                break;
            case ReportAction.LockUser:
                var owner = await OwnerAsync(type, targetId, ct)
                    ?? throw new AppException(404, "REPORT_TARGET_NOT_FOUND", "The reported item was not found.");
                var user = await admin.GetUserAsync(owner, ct);
                if (user is { Status: UserStatus.Active })
                    await adminUsers.LockAsync(actorId, actorIsAdmin, owner, new LockUserRequest(note), ct);
                break;
            case ReportAction.None when type == ReportTargetType.Room && Guid.TryParse(targetId, out var roomId):
                // BR-36: tin bị hệ thống tự ẩn (ReviewedById = null) mà báo cáo không đúng thì mở lại.
                if (await admin.GetRoomAsync(roomId, ct) is { ApprovalStatus: ApprovalStatus.Suspended, ReviewedById: null })
                    await roomReview.ReopenAsync(actorId, roomId, ct);
                break;
            case ReportAction.None when type == ReportTargetType.RoommateProfile && Guid.TryParse(targetId, out var ownerId):
                // BR-36: bỏ qua báo cáo thì hồ sơ bị tạm ẩn hiện lại. Hồ sơ chỉ bị tạm ẩn khi có báo cáo đang mở (tự tạm ẩn)
                // hoặc do chính Admin chọn HideContent, lúc đó mọi báo cáo đang mở đã đóng, nên ở đây chỉ gặp trường hợp tự tạm ẩn.
                if (await admin.GetRoommateProfileAsync(ownerId, ct) is { SuspendedAt: not null } suspended)
                {
                    suspended.SuspendedAt = null;
                    audit.Add(new AuditLog
                    {
                        ActorId = actorId, Action = AuditAction.ReopenRoommateProfile, TargetType = AuditTarget.RoommateProfile,
                        TargetId = ownerId.ToString(), Reason = note, CreatedAt = now,
                    });
                }
                break;
        }

        await unitOfWork.SaveChangesAsync(ct);
        return new ResolveReportResult(open.Count, status, action);
    }

    private async Task HideAsync(Guid actorId, string type, string targetId, string note, DateTime now, CancellationToken ct)
    {
        switch (type)
        {
            case ReportTargetType.Room:
                var room = await admin.GetRoomAsync(ParseGuid(targetId), ct) ?? throw TargetNotFound();
                // Tin đã bị tự ẩn (BR-36) hoặc chưa hiển thị thì giữ nguyên trạng thái.
                if (room.ApprovalStatus == ApprovalStatus.Approved)
                    await roomReview.SuspendAsync(actorId, room.Id, new SuspendRoomRequest(note), ct);
                break;
            case ReportTargetType.Review:
                var review = await admin.GetReviewAsync(ParseGuid(targetId), ct) ?? throw TargetNotFound();
                if (!review.IsHidden) await reviews.SetHiddenAsync(actorId, review.Id, true, note, ct);
                break;
            case ReportTargetType.Message:
                var message = await admin.GetMessageAsync(long.TryParse(targetId, out var id) ? id : 0, ct) ?? throw TargetNotFound();
                if (message.DeletedAt is null)
                {
                    message.DeletedAt = now;
                    audit.Add(new AuditLog
                    {
                        ActorId = actorId, Action = AuditAction.HideMessage, TargetType = AuditTarget.Message, TargetId = targetId,
                        Reason = note, CreatedAt = now,
                    });
                }
                break;
            case ReportTargetType.RoommateProfile:
                // Tạm ẩn (BR-36); người dùng không tự gỡ được. Đã bị tự tạm ẩn thì giữ nguyên.
                var profile = await admin.GetRoommateProfileAsync(ParseGuid(targetId), ct) ?? throw TargetNotFound();
                if (profile.SuspendedAt is null)
                {
                    profile.SuspendedAt = now;
                    audit.Add(new AuditLog
                    {
                        ActorId = actorId, Action = AuditAction.SuspendRoommateProfile, TargetType = AuditTarget.RoommateProfile,
                        TargetId = profile.UserId.ToString(), Reason = note, CreatedAt = now,
                    });
                }
                break;
        }
    }

    /// <summary>
    /// Người đăng nội dung bị báo cáo: chủ trọ của tin, người viết đánh giá, người gửi tin nhắn, chính người bị báo cáo,
    /// hoặc chủ hồ sơ ở ghép (target_id chính là user_id).
    /// </summary>
    private async Task<Guid?> OwnerAsync(string type, string targetId, CancellationToken ct) => type switch
    {
        ReportTargetType.Room => (await admin.GetRoomAsync(ParseGuid(targetId), ct))?.Property.LandlordId,
        ReportTargetType.Review => (await admin.GetReviewAsync(ParseGuid(targetId), ct))?.ReviewerId,
        ReportTargetType.Message => (await admin.GetMessageAsync(long.TryParse(targetId, out var id) ? id : 0, ct))?.SenderId,
        ReportTargetType.User or ReportTargetType.RoommateProfile => Guid.TryParse(targetId, out var uid) ? uid : null,
        _ => null,
    };

    /// <summary>Tóm tắt đối tượng để Admin xem nhanh; đối tượng đã bị xóa thì Title null.</summary>
    private async Task<ReportTargetSummary> SummaryAsync(string type, string id, CancellationToken ct)
    {
        switch (type)
        {
            case ReportTargetType.Room when Guid.TryParse(id, out var roomId) && await admin.GetRoomAsync(roomId, ct) is { } room:
                return new(type, id, room.Title, Clip(room.Description),
                    room.ApprovalStatus == ApprovalStatus.Suspended || room.Status == RoomStatus.Hidden, Owner(room.Property.Landlord));
            case ReportTargetType.Review when Guid.TryParse(id, out var reviewId) && await admin.GetReviewAsync(reviewId, ct) is { } review:
                return new(type, id, review.Room.Title, Clip(review.Comment), review.IsHidden, Owner(review.Reviewer));
            case ReportTargetType.Message when long.TryParse(id, out var messageId) && await admin.GetMessageAsync(messageId, ct) is { } message:
                return new(type, id, null, Clip(message.Content), message.DeletedAt is not null,
                    message.Sender is null ? null : Owner(message.Sender));
            case ReportTargetType.User when Guid.TryParse(id, out var userId) && await admin.GetUserAsync(userId, ct) is { } user:
                return new(type, id, user.FullName, user.Email, user.Status == UserStatus.Locked, Owner(user));
            case ReportTargetType.Conversation when Guid.TryParse(id, out var cid) && await admin.GetConversationAsync(cid, ct) is { } c:
                return new(type, id, $"{c.UserA?.FullName} - {c.UserB?.FullName}", null, false, null);
            // Hồ sơ ở ghép: tên chủ hồ sơ và lời giới thiệu; "đã ẩn" khi bị tạm ẩn hoặc chủ hồ sơ đã tắt.
            case ReportTargetType.RoommateProfile when Guid.TryParse(id, out var ownerId) && await admin.GetRoommateProfileAsync(ownerId, ct) is { } profile:
                return new(type, id, profile.User.FullName, Clip(profile.Bio), profile.SuspendedAt is not null || !profile.IsActive, Owner(profile.User));
            default:
                return new(type, id, null, null, false, null);
        }
    }

    private static (string Action, string? Note) Validate(string type, ResolveReportRequest r)
    {
        var errors = new Dictionary<string, string[]>();
        var allowed = Actions[type];
        var action = allowed.FirstOrDefault(a => string.Equals(a, r.Action?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (action is null) errors["action"] = [$"Action for {type} must be one of: {string.Join(", ", allowed)}."];
        var note = string.IsNullOrWhiteSpace(r.Note) ? null : r.Note.Trim();
        if (note is { Length: > MaxNote }) errors["note"] = [$"Note must not exceed {MaxNote} characters."];
        // BR-82: ẩn nội dung hoặc khóa tài khoản phải có lý do, gửi cho người bị xử lý.
        else if (note is null && action is not null && action != ReportAction.None) errors["note"] = ["A note is required for this action."];
        if (errors.Count > 0) throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.") { Errors = errors };
        return (action!, note);
    }

    private static string ParseType(string value) =>
        Types.FirstOrDefault(t => string.Equals(t, value.Trim(), StringComparison.OrdinalIgnoreCase))
        ?? throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.")
        { Errors = new Dictionary<string, string[]> { ["targetType"] = [$"Target type must be one of: {string.Join(", ", Types)}."] } };

    private static Guid ParseGuid(string id) => Guid.TryParse(id, out var g) ? g : throw TargetNotFound();

    private static AppException TargetNotFound() => new(404, "REPORT_TARGET_NOT_FOUND", "The reported item was not found.");

    private static LandlordSummary Owner(User u) => new(u.Id, u.FullName, u.Phone, u.Email);

    private static string? Clip(string? text) => text is { Length: > 300 } ? text[..300] + "…" : text;

    private DateTime Now() => timeProvider.GetUtcNow().UtcDateTime;
}
