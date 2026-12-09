using System.Globalization;
using System.Text.Json;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Application.Validators;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;
using RoomMate.Domain.Entities;
using RoomMate.Domain.Enums;
using RoomMate.Domain.Exceptions;

namespace RoomMate.Application.Services;

/// <summary>FR-RM-01 đến FR-RM-08, BR-40 đến BR-45 (tìm bạn ở ghép).</summary>
public sealed class RoommateService(
    IRoommateRepository roommates,
    IUserRepository users,
    ICampusRepository campuses,
    IChatRepository chat,
    INotificationService notifications,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : IRoommateService
{
    public const int PageSize = 20;

    /// <summary>BR-44: tối đa lời mời đang chờ một người gửi.</summary>
    public const int MaxPendingSent = 10;

    /// <summary>FR-RM-08: điểm tối thiểu để báo "hồ sơ mới hợp với bạn".</summary>
    public const int MatchNotifyScore = 80;

    /// <summary>
    /// shortcut: gợi ý và job chấm điểm trong bộ nhớ sau khi lọc cứng ở database, mỗi lần tối đa chừng này hồ sơ (cập nhật gần nhất
    /// trước); ngoài mức này hồ sơ cũ hơn không được xét. Đủ cho vài nghìn hồ sơ đang bật mỗi tỉnh; đông hơn thì chuyển công thức điểm
    /// vào SQL hoặc lưu điểm tính sẵn.
    /// </summary>
    public const int MaxCandidates = 2000;

    /// <summary>BR-44.</summary>
    public static readonly TimeSpan InvitationLifetime = TimeSpan.FromDays(7);

    /// <summary>BR-44: bị từ chối thì sau chừng này mới mời lại được cùng người đó.</summary>
    public static readonly TimeSpan ReinviteAfterDecline = TimeSpan.FromDays(30);

    /// <summary>BR-41: không cập nhật chừng này thì hồ sơ tự tắt.</summary>
    public static readonly TimeSpan DeactivateAfter = TimeSpan.FromDays(60);

    /// <summary>BR-41: báo trước khi tự tắt.</summary>
    public static readonly TimeSpan RemindBefore = TimeSpan.FromDays(3);

    /// <summary>FR-RM-08: hồ sơ được tạo hoặc bật lại trong chừng này thì là "hồ sơ mới".</summary>
    public static readonly TimeSpan NewProfileWindow = TimeSpan.FromHours(24);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // ----- FR-RM-01, FR-RM-02, FR-RM-06 -----

    public async Task<MyRoommateProfileResponse> GetMineAsync(Guid userId, CancellationToken ct)
    {
        var profile = await roommates.GetProfileAsync(userId, ct) ?? throw ProfileNotFound();
        return await ToMineAsync(profile, ct);
    }

    public async Task<(MyRoommateProfileResponse Profile, bool Created)> SaveAsync(Guid userId, RoommateProfileRequest request, CancellationToken ct)
    {
        var user = await EnsureActiveUserAsync(userId, ct);
        var profile = await roommates.GetProfileAsync(userId, ct);
        if (profile is null) EnsureComplete(user);
        var now = Now();
        var input = RoommateValidator.ValidateProfile(request, Today(now));
        var (provinceCode, campus) = await ResolveAreaAsync(input, ct);
        await EnsureRoomAsync(userId, profile, input, ct);

        var created = profile is null;
        if (profile is null)
        {
            // BR-40: mỗi người một hồ sơ (khóa chính user_id); tạo xong là bật luôn.
            profile = new RoommateProfile { UserId = userId, IsActive = true, CreatedAt = now };
            roommates.AddProfile(profile);
        }

        // Sửa không tự bật lại hồ sơ đang tắt; updated_at mới làm mới mốc 60 ngày của BR-41.
        profile.CampusId = input.CampusId;
        profile.Campus = campus;
        profile.ProvinceCode = provinceCode;
        profile.PreferredWardIds = input.WardIds;
        profile.BudgetMin = input.BudgetMin;
        profile.BudgetMax = input.BudgetMax;
        profile.MoveInDate = input.MoveInDate;
        profile.PreferredGender = input.PreferredGender;
        profile.SleepSchedule = input.SleepSchedule;
        profile.Cleanliness = input.Cleanliness;
        profile.NoiseTolerance = input.NoiseTolerance;
        profile.Smokes = input.Smokes;
        profile.HasPet = input.HasPet;
        profile.AcceptsPet = input.AcceptsPet;
        profile.GuestFrequency = input.GuestFrequency;
        profile.Bio = input.Bio;
        profile.RoomId = input.RoomId;
        profile.TenancyId = input.TenancyId;
        profile.HasRoom = input.RoomId is not null || input.TenancyId is not null;
        profile.UpdatedAt = now;
        await unitOfWork.SaveChangesAsync(ct);
        return (await ToMineAsync(profile, ct), created);
    }

    public async Task<MyRoommateProfileResponse> SetActiveAsync(Guid userId, RoommateActiveRequest request, CancellationToken ct)
    {
        if (request.IsActive is not { } active) throw Invalid("isActive", "Say whether the profile should be on or off.");
        var user = await EnsureActiveUserAsync(userId, ct);
        var profile = await roommates.GetProfileAsync(userId, ct) ?? throw ProfileNotFound();
        var now = Now();
        if (active)
        {
            // BR-40 kiểm tra lại khi bật; bật lại tính lại mốc 60 ngày từ đầu. Hồ sơ đang bị tạm ẩn vẫn bật được nhưng chỉ hiện
            // trong gợi ý khi Admin gỡ tạm ẩn (người dùng không tự gỡ được - BR-36).
            EnsureComplete(user);
            profile.IsActive = true;
            profile.DeactivatedAt = null;
            profile.UpdatedAt = now;
        }
        else if (profile.IsActive)
        {
            profile.IsActive = false;
            profile.DeactivatedAt = now;
            profile.UpdatedAt = now;
        }

        await unitOfWork.SaveChangesAsync(ct);
        return await ToMineAsync(profile, ct);
    }

    // ----- FR-RM-03, FR-RM-04 -----

    public async Task<PagedResponse<RoommateCardResponse>> GetSuggestionsAsync(Guid userId, RoommateSuggestionQuery query, CancellationToken ct)
    {
        RoommateValidator.ValidateSuggestionQuery(query);
        var me = await RequireViewerAsync(userId, ct);
        var page = Math.Max(1, query.Page);
        var now = Now();

        // shortcut: xem MaxCandidates. Lọc cứng làm ở database; chấm lại IsMatch trong bộ nhớ để chắc chắn khớp hàm thuần.
        var candidates = await roommates.FindMatchesAsync(me,
            new RoommateMatchFilter(query.CampusId, query.BudgetMin, query.BudgetMax, query.HasRoom, Limit: MaxCandidates), ct);
        var ranked = candidates.Where(p => RoommateScorer.IsMatch(me, p))
            .Select(p => (Profile: p, Score: RoommateScorer.Score(me, p).Total))
            .OrderByDescending(x => x.Score).ThenByDescending(x => x.Profile.UpdatedAt)
            .ToList();
        var items = ranked.Skip((page - 1) * PageSize).Take(PageSize).Select(x => ToCard(x.Profile, x.Score, now)).ToList();
        return new PagedResponse<RoommateCardResponse>(items, page, PageSize, ranked.Count);
    }

    public async Task<RoommateDetailResponse> GetDetailAsync(Guid viewerId, Guid userId, CancellationToken ct)
    {
        var me = await RequireViewerAsync(viewerId, ct);
        var them = await FindViewableAsync(viewerId, userId, ct) ?? throw ProfileNotFound();
        var score = RoommateScorer.Score(me, them);
        var wards = await roommates.GetWardsAsync(them.PreferredWardIds, ct);
        var u = them.User;
        return new RoommateDetailResponse(
            u.Id, u.FullName, u.AvatarUrl, u.Gender, Age(u.DateOfBirth, Now()), Campus(them.Campus), them.ProvinceCode,
            ProvinceName(them, wards), Wards(them, wards), them.BudgetMin, them.BudgetMax, them.MoveInDate, them.PreferredGender,
            them.SleepSchedule, them.Cleanliness, them.NoiseTolerance, them.Smokes, them.HasPet, them.AcceptsPet, them.GuestFrequency,
            them.Bio, them.HasRoom, await RoomCardAsync(them, ct), score.Total,
            score.Items.Select(i => new RoommateScoreLine(i.Criterion, Math.Round(i.Points, 2), i.MaxPoints, i.MyValue, i.TheirValue, i.IsSame))
                .ToList(),
            them.UpdatedAt);
    }

    // ----- FR-RM-05 -----

    public async Task<RoommateInvitationResponse> InviteAsync(Guid senderId, Guid recipientId, RoommateInvitationRequest request,
        CancellationToken ct)
    {
        var message = RoommateValidator.ValidateInvitationMessage(request.Message);
        var sender = await EnsureActiveUserAsync(senderId, ct);
        // 1. Người gửi có hồ sơ đang bật, không bị tạm ẩn.
        var me = await RequireViewerAsync(senderId, ct);
        // 2. Người nhận xem được và cặp qua lọc cứng BR-42.
        var them = await FindViewableAsync(senderId, recipientId, ct);
        if (them is null || !RoommateScorer.IsMatch(me, them)) throw ProfileNotFound();
        var now = Now();
        // 3, 4. Đã kết nối hoặc đã có lời mời đang chờ giữa hai người.
        await EnsureNoOpenInvitationAsync(senderId, recipientId, now, ct);
        // 5. BR-44: tối đa 10 lời mời đang chờ.
        if (await roommates.CountPendingSentAsync(senderId, now, ct) >= MaxPendingSent)
            throw new AppException(409, "ROOMMATE_INVITATION_LIMIT",
                $"You already have {MaxPendingSent} pending invitations. Wait for replies or cancel one first.");
        // 6. BR-44: bị chính người này từ chối thì 30 ngày sau mới mời lại.
        if (await roommates.GetLastDeclinedAtAsync(senderId, recipientId, ct) is { } declinedAt && declinedAt + ReinviteAfterDecline > now)
            throw new AppException(409, "ROOMMATE_REINVITE_TOO_SOON", "This user declined your invitation recently. You can invite them again later.")
            { RetryAfterSeconds = (int)Math.Ceiling((declinedAt + ReinviteAfterDecline - now).TotalSeconds) };

        var invitation = new Conversation
        {
            Id = Guid.CreateVersion7(), Type = ConversationType.Roommate, UserAId = senderId, UserBId = recipientId,
            RequestStatus = RoommateRequestStatus.Pending, RequestMessage = message, RequestExpiresAt = now + InvitationLifetime,
            CreatedAt = now, UpdatedAt = now,
        };
        if (!await roommates.TryAddInvitationAsync(invitation, ct))
        {
            // Hai người mời nhau cùng lúc: unique index ux_conversations_roommate_pair chặn bản thứ hai; báo đúng trạng thái của cặp.
            await EnsureNoOpenInvitationAsync(senderId, recipientId, now, ct);
            throw new AppException(409, "ROOMMATE_INVITATION_PENDING", "An invitation between you two is already pending.");
        }

        await notifications.NotifyAsync(recipientId, NotificationType.RoommateInvitation,
            new Dictionary<string, string> { ["name"] = sender.FullName },
            new Dictionary<string, string> { ["conversationId"] = invitation.Id.ToString(), ["userId"] = senderId.ToString() }, ct);
        return new RoommateInvitationResponse(invitation.Id, ToCard(them, RoommateScorer.Score(me, them).Total, now), message,
            invitation.RequestExpiresAt.Value, now);
    }

    public async Task<List<RoommateInvitationResponse>> GetInvitationsAsync(Guid userId, string? box, CancellationToken ct)
    {
        var received = string.IsNullOrWhiteSpace(box) || string.Equals(box.Trim(), "received", StringComparison.OrdinalIgnoreCase);
        if (!received && !string.Equals(box!.Trim(), "sent", StringComparison.OrdinalIgnoreCase))
            throw Invalid("box", "Box must be one of: received, sent.");

        var now = Now();
        var me = await roommates.GetProfileAsync(userId, ct);
        var items = await roommates.GetPendingInvitationsAsync(userId, received, now, ct);
        return items.Select(c =>
        {
            var other = received ? c.UserA! : c.UserB!;
            var profile = other.RoommateProfile!;
            profile.User = other;
            var score = me is null ? 0 : RoommateScorer.Score(me, profile).Total;
            return new RoommateInvitationResponse(c.Id, ToCard(profile, score, now), c.RequestMessage, c.RequestExpiresAt!.Value, c.CreatedAt);
        }).ToList();
    }

    public async Task<RoommateInvitationActionResponse> AcceptAsync(Guid userId, Guid conversationId, CancellationToken ct)
    {
        var me = await EnsureActiveUserAsync(userId, ct);
        var invitation = await FindInvitationAsync(userId, conversationId, asRecipient: true, ct);
        var now = Now();
        await EnsurePendingAsync(invitation, now, ct);
        if (!await roommates.TransitionAsync(invitation.Id, RoommateRequestStatus.Accepted, now, ct)) throw NotPending();

        // Lời nhắn của lời mời thành tin nhắn đầu tiên của người mời để cuộc chat có ngữ cảnh; cả hai đã đọc tin này.
        if (invitation.RequestMessage is { } text)
        {
            var first = new Message
            {
                ConversationId = invitation.Id, SenderId = invitation.UserAId, Type = MessageType.Text, Content = text, ImageUrls = [],
                CreatedAt = now,
            };
            chat.AddMessage(first);
            await unitOfWork.SaveChangesAsync(ct);
            await roommates.MarkBothReadAsync(invitation.Id, first.Id, ct);
        }

        await notifications.NotifyAsync(invitation.UserAId!.Value, NotificationType.RoommateInvitationAccepted,
            new Dictionary<string, string> { ["name"] = me.FullName },
            new Dictionary<string, string> { ["conversationId"] = invitation.Id.ToString(), ["userId"] = userId.ToString() }, ct);
        return new RoommateInvitationActionResponse(invitation.Id, RoommateRequestStatus.Accepted);
    }

    public async Task<RoommateInvitationActionResponse> DeclineAsync(Guid userId, Guid conversationId, CancellationToken ct)
    {
        var invitation = await FindInvitationAsync(userId, conversationId, asRecipient: true, ct);
        var now = Now();
        await EnsurePendingAsync(invitation, now, ct);
        // Không báo người mời (tránh gây khó xử); responded_at là mốc tính 30 ngày mời lại.
        if (!await roommates.TransitionAsync(invitation.Id, RoommateRequestStatus.Declined, now, ct)) throw NotPending();
        return new RoommateInvitationActionResponse(invitation.Id, RoommateRequestStatus.Declined);
    }

    public async Task<RoommateInvitationActionResponse> CancelAsync(Guid userId, Guid conversationId, CancellationToken ct)
    {
        var invitation = await FindInvitationAsync(userId, conversationId, asRecipient: false, ct);
        var now = Now();
        await EnsurePendingAsync(invitation, now, ct);
        if (!await roommates.TransitionAsync(invitation.Id, RoommateRequestStatus.Cancelled, now, ct)) throw NotPending();
        return new RoommateInvitationActionResponse(invitation.Id, RoommateRequestStatus.Cancelled);
    }

    // ----- FR-RM-07 -----

    public async Task HideAsync(Guid userId, Guid targetUserId, CancellationToken ct)
    {
        if (userId == targetUserId) throw Invalid("userId", "You cannot hide your own profile.");
        if (await users.GetByIdAsync(targetUserId, ct) is null) throw new AppException(404, "USER_NOT_FOUND", "User not found.");
        await roommates.HideAsync(userId, targetUserId, Now(), ct);
    }

    public Task UnhideAsync(Guid userId, Guid targetUserId, CancellationToken ct) => roommates.UnhideAsync(userId, targetUserId, ct);

    public async Task<List<HiddenRoommateResponse>> GetHiddenAsync(Guid userId, CancellationToken ct) =>
        (await roommates.GetHiddenAsync(userId, ct)).Select(b => new HiddenRoommateResponse(ChatService.Person(b.Blocked), b.CreatedAt)).ToList();

    // ----- Job: BR-41, BR-44, FR-RM-08 -----

    public async Task<RoommateJobResult> RunScheduledAsync(CancellationToken ct)
    {
        var now = Now();
        var expired = await roommates.ExpireInvitationsAsync(now, ct);

        // BR-41: tắt trước rồi mới nhắc, để hồ sơ đã quá 60 ngày không nhận cả hai thông báo.
        var cutoff = now - DeactivateAfter;
        var deactivated = 0;
        foreach (var userId in await roommates.GetStaleProfileIdsAsync(cutoff, ct))
        {
            if (!await roommates.DeactivateStaleAsync(userId, cutoff, now, ct)) continue;
            deactivated++;
            await notifications.NotifyAsync(userId, NotificationType.RoommateProfileDeactivated, new Dictionary<string, string>(),
                new Dictionary<string, string> { ["userId"] = userId.ToString() }, ct);
        }

        // Nhắc khi đủ 57 ngày chưa cập nhật; mỗi chu kỳ (tính từ updated_at) chỉ nhắc một lần.
        var reminded = 0;
        foreach (var userId in await roommates.GetProfilesToRemindAsync(cutoff + RemindBefore, NotificationType.RoommateProfileExpiring, ct))
        {
            reminded++;
            await notifications.NotifyAsync(userId, NotificationType.RoommateProfileExpiring, new Dictionary<string, string>(),
                new Dictionary<string, string> { ["userId"] = userId.ToString() }, ct);
        }

        return new RoommateJobResult(expired, reminded, deactivated, await NotifyNewMatchesAsync(now, ct));
    }

    /// <summary>
    /// FR-RM-08. Hồ sơ mới = đang hiển thị và được tạo hoặc cập nhật (gồm bật lại) trong 24 giờ qua. Mỗi người có hồ sơ đang hiển thị
    /// nhận tối đa một thông báo mỗi ngày (giờ Việt Nam) về các hồ sơ mới qua lọc cứng với mình và đạt từ 80 điểm.
    /// Cửa sổ 24 giờ và chu kỳ chạy: job chạy mỗi giờ nên mỗi hồ sơ mới nằm trong cửa sổ của khoảng 24 lượt chạy, đủ để người nhận
    /// đã được báo trong ngày vẫn được báo vào lượt đầu tiên của ngày hôm sau. Để không báo lại cùng hồ sơ vào hôm sau, cửa sổ của
    /// từng người bắt đầu từ lúc muộn hơn giữa (now - 24 giờ) và lần nhận RoommateMatch gần nhất: hồ sơ đã có mặt trong lần báo trước
    /// không còn được tính.
    /// shortcut: một truy vấn lọc cứng cho mỗi hồ sơ mới; nhiều hồ sơ mới mỗi giờ thì gộp thành một truy vấn.
    /// </summary>
    private async Task<int> NotifyNewMatchesAsync(DateTime now, CancellationToken ct)
    {
        var fresh = await roommates.GetNewProfilesAsync(now - NewProfileWindow, ct);
        if (fresh.Count == 0) return 0;

        var matches = new Dictionary<Guid, List<(RoommateProfile Profile, int Score)>>();
        foreach (var profile in fresh)
        {
            var recipients = await roommates.FindMatchesAsync(profile, new RoommateMatchFilter(HiddenByCandidate: true, Limit: MaxCandidates), ct);
            foreach (var recipient in recipients.Where(r => RoommateScorer.IsMatch(r, profile)))
            {
                var score = RoommateScorer.Score(recipient, profile).Total;
                if (score < MatchNotifyScore) continue;
                if (!matches.TryGetValue(recipient.UserId, out var list)) matches[recipient.UserId] = list = [];
                list.Add((profile, score));
            }
        }

        if (matches.Count == 0) return 0;
        var todayStart = now.AddHours(7).Date.AddHours(-7);
        var lastSent = await roommates.GetLastNotificationAtAsync(matches.Keys.ToList(), NotificationType.RoommateMatch, ct);
        var sent = 0;
        foreach (var (recipientId, list) in matches)
        {
            DateTime? last = lastSent.TryGetValue(recipientId, out var at) ? at : null;
            if (last >= todayStart) continue;   // hôm nay đã báo
            var unseen = list.Where(x => last is null || x.Profile.CreatedAt > last || x.Profile.UpdatedAt > last).ToList();
            if (unseen.Count == 0) continue;

            var top = unseen.OrderByDescending(x => x.Score).ThenByDescending(x => x.Profile.UpdatedAt).First();
            var count = unseen.Count.ToString(CultureInfo.InvariantCulture);
            await notifications.NotifyAsync(recipientId, NotificationType.RoommateMatch,
                new Dictionary<string, string>
                {
                    ["count"] = count,
                    ["matches"] = unseen.Count == 1 ? "1 new roommate profile matches" : $"{count} new roommate profiles match",
                },
                new Dictionary<string, string> { ["count"] = count, ["userId"] = top.Profile.UserId.ToString() }, ct);
            sent++;
        }

        return sent;
    }

    // ----- Hỗ trợ -----

    private async Task<User> EnsureActiveUserAsync(Guid userId, CancellationToken ct)
    {
        var user = await users.GetByIdAsync(userId, ct) ?? throw new AppException(401, "UNAUTHORIZED", "Please sign in again.");
        if (user.Status == UserStatus.Locked)
            throw new AppException(403, "ACCOUNT_LOCKED", $"Your account has been locked. Reason: {user.LockReason}");
        return user;
    }

    /// <summary>BR-40: hồ sơ ở ghép cần ảnh đại diện và giới tính trong hồ sơ người dùng.</summary>
    private static void EnsureComplete(User user)
    {
        if (string.IsNullOrWhiteSpace(user.AvatarUrl) || user.Gender is null)
            throw new AppException(409, "PROFILE_INCOMPLETE", "Add a profile photo and your gender before using roommate matching.");
    }

    /// <summary>Gợi ý, chi tiết, gửi lời mời: người dùng phải có hồ sơ đang bật và không bị tạm ẩn.</summary>
    private async Task<RoommateProfile> RequireViewerAsync(Guid userId, CancellationToken ct)
    {
        var profile = await roommates.GetProfileAsync(userId, ct);
        return profile is { IsActive: true, SuspendedAt: null }
            ? profile
            : throw new AppException(409, "ROOMMATE_PROFILE_REQUIRED", "Turn on your roommate profile to see and invite other roommates.");
    }

    /// <summary>Hồ sơ người khác mà người xem được thấy: đang hiển thị, không chặn nhau (BR-31), người xem chưa ẩn (FR-RM-07).</summary>
    private async Task<RoommateProfile?> FindViewableAsync(Guid viewerId, Guid userId, CancellationToken ct)
    {
        if (viewerId == userId) return null;
        var profile = await roommates.GetVisibleProfileAsync(userId, ct);
        if (profile is null || await roommates.IsBlockedEitherWayAsync(viewerId, userId, ct) || await roommates.IsHiddenAsync(viewerId, userId, ct))
            return null;
        return profile;
    }

    /// <summary>
    /// Mã tỉnh suy ra từ trường hoặc các xã/phường (BR-42c). Xã/phường phải tồn tại, còn dùng và cùng một tỉnh; trường phải tồn tại,
    /// chưa bị ẩn và cùng tỉnh với các xã/phường.
    /// </summary>
    private async Task<(string ProvinceCode, Campus? Campus)> ResolveAreaAsync(RoommateProfileInput input, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        var wards = await roommates.GetWardsAsync(input.WardIds, ct);
        if (wards.Count != input.WardIds.Count) errors["preferredWardIds"] = ["One or more selected wards do not exist."];
        else if (wards.Any(w => w.RetiredAt is not null))
            errors["preferredWardIds"] = ["A selected ward no longer exists after an administrative merger. Choose the ward it now belongs to."];
        else if (wards.Select(w => w.ProvinceCode).Distinct().Count() > 1) errors["preferredWardIds"] = ["All wards must be in the same province."];

        Campus? campus = null;
        if (input.CampusId is { } campusId)
        {
            campus = await campuses.GetWithWardAsync(campusId, ct);
            if (campus is null || campus.IsHidden) errors["campusId"] = ["The selected campus does not exist."];
            else if (errors.Count == 0 && wards.Count > 0 && campus.Ward.ProvinceCode != wards[0].ProvinceCode)
                errors["campusId"] = ["The campus must be in the same province as the chosen wards."];
        }

        if (errors.Count > 0) throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.") { Errors = errors };
        return (campus?.Ward.ProvinceCode ?? wards[0].ProvinceCode, campus);
    }

    /// <summary>
    /// FR-RM-06: phòng gắn vào phải đang hiển thị công khai (BR-20); lượt thuê phải đang hoạt động và mình là thành viên đang ở.
    /// Chỉ kiểm tra khi đổi: phòng/lượt thuê đã gắn mà sau này không còn hợp lệ thì vẫn sửa được hồ sơ (trang chi tiết chỉ không hiện thẻ phòng).
    /// </summary>
    private async Task EnsureRoomAsync(Guid userId, RoommateProfile? current, RoommateProfileInput input, CancellationToken ct)
    {
        if (input.RoomId is { } roomId && roomId != current?.RoomId && await roommates.GetPublicRoomAsync(roomId, ct) is null)
            throw Invalid("roomId", "This room is not available. Choose a listing that is currently visible.");
        if (input.TenancyId is { } tenancyId && tenancyId != current?.TenancyId
            && await roommates.GetMemberTenancyAsync(tenancyId, userId, ct) is null)
            throw Invalid("tenancyId", "You are not living in this tenancy.");
    }

    /// <summary>Thẻ phòng chỉ khi phòng/lượt thuê vẫn hợp lệ (FR-RM-06); không hợp lệ thì bỏ thẻ, không lỗi.</summary>
    private async Task<RoommateRoomCard?> RoomCardAsync(RoommateProfile p, CancellationToken ct)
    {
        if (p.RoomId is { } roomId)
            return await roommates.GetPublicRoomAsync(roomId, ct) is { } room ? RoomCard(room, null, room.Title, room.MonthlyRent) : null;
        if (p.TenancyId is not { } tenancyId || await roommates.GetMemberTenancyAsync(tenancyId, p.UserId, ct) is not { } tenancy) return null;

        // Lượt thuê gắn với tin còn mở được (đã duyệt, chủ trọ không ẩn, không bị khóa) thì kèm thông tin phòng; phòng tự quản chỉ có tên.
        var linked = tenancy.Room is { ApprovalStatus: ApprovalStatus.Approved } r && r.Status != RoomStatus.Hidden
                     && r.Property.Landlord.Status == UserStatus.Active ? r : null;
        return RoomCard(linked, tenancy.Id, tenancy.DisplayName, tenancy.MonthlyRent);
    }

    private static RoommateRoomCard RoomCard(Room? room, Guid? tenancyId, string title, long rent) => room is null
        ? new RoommateRoomCard(null, tenancyId, title, null, rent, null, null, null, null)
        : new RoommateRoomCard(room.Id, tenancyId, title, Cover(room.Images), rent, room.RoomType, room.AreaM2,
            room.Property.Ward.Name, room.Property.Ward.ProvinceName);

    private static string? Cover(string images) => (JsonSerializer.Deserialize<List<ValidRoomImage>>(images, Json) ?? []).FirstOrDefault()?.Url;

    private async Task EnsureNoOpenInvitationAsync(Guid senderId, Guid recipientId, DateTime now, CancellationToken ct)
    {
        foreach (var c in await roommates.GetOpenPairAsync(senderId, recipientId, ct))
        {
            if (c.RequestStatus == RoommateRequestStatus.Accepted)
                throw WithConversation(new AppException(409, "ROOMMATE_ALREADY_CONNECTED", "You are already connected. Open your chat."), c.Id);
            // Lời mời đã quá hạn mà job chưa chạy: chuyển Expired ngay để không chặn lời mời mới.
            if (c.RequestExpiresAt <= now)
            {
                await roommates.TransitionAsync(c.Id, RoommateRequestStatus.Expired, now, ct);
                continue;
            }

            throw c.UserAId == recipientId
                ? WithConversation(new AppException(409, "ROOMMATE_INVITATION_RECEIVED", "This user already invited you. Accept their invitation instead."), c.Id)
                : WithConversation(new AppException(409, "ROOMMATE_INVITATION_PENDING", "You already invited this user. Wait for their reply."), c.Id);
        }
    }

    /// <summary>Lỗi 409 kèm conversationId trong error.errors để app mở đúng lời mời hoặc cuộc chat.</summary>
    private static AppException WithConversation(AppException ex, Guid conversationId) =>
        new(ex.StatusCode, ex.Code, ex.Message) { Errors = new Dictionary<string, string[]> { ["conversationId"] = [conversationId.ToString()] } };

    /// <summary>Lời mời mà người dùng là người nhận (<paramref name="asRecipient"/>) hoặc người gửi; người kia đã xóa tài khoản thì như không có.</summary>
    private async Task<Conversation> FindInvitationAsync(Guid userId, Guid conversationId, bool asRecipient, CancellationToken ct)
    {
        var c = await roommates.GetInvitationAsync(conversationId, ct);
        if (c is null || c.UserA is null || c.UserB is null || (c.UserAId != userId && c.UserBId != userId))
            throw new AppException(404, "ROOMMATE_INVITATION_NOT_FOUND", "Invitation not found.");
        if ((c.UserBId == userId) != asRecipient)
            throw new AppException(403, "ROOMMATE_INVITATION_FORBIDDEN",
                asRecipient ? "Only the invited user can answer this invitation." : "Only the user who sent this invitation can cancel it.");
        return c;
    }

    private async Task EnsurePendingAsync(Conversation c, DateTime now, CancellationToken ct)
    {
        if (c.RequestStatus != RoommateRequestStatus.Pending) throw NotPending();
        if (c.RequestExpiresAt > now) return;
        await roommates.TransitionAsync(c.Id, RoommateRequestStatus.Expired, now, ct);
        throw new AppException(409, "ROOMMATE_INVITATION_EXPIRED", "This invitation has expired.");
    }

    private static AppException NotPending() =>
        new(409, "ROOMMATE_INVITATION_NOT_PENDING", "This invitation has already been answered or cancelled.");

    private static AppException ProfileNotFound() => new(404, "ROOMMATE_PROFILE_NOT_FOUND", "Roommate profile not found.");

    private static AppException Invalid(string field, string message) =>
        new(400, "VALIDATION_FAILED", "One or more fields are invalid.") { Errors = new Dictionary<string, string[]> { [field] = [message] } };

    private DateTime Now() => timeProvider.GetUtcNow().UtcDateTime;

    private static DateOnly Today(DateTime utc) => DateOnly.FromDateTime(utc.AddHours(7));

    /// <summary>BR-45: tuổi theo ngày Việt Nam; null nếu không khai ngày sinh.</summary>
    internal static int? Age(DateOnly? dateOfBirth, DateTime nowUtc)
    {
        if (dateOfBirth is not { } birth) return null;
        var today = Today(nowUtc);
        var age = today.Year - birth.Year;
        return birth > today.AddYears(-age) ? age - 1 : age;
    }

    private static RoommateCampusSummary? Campus(Campus? c) => c is null ? null : new(c.Id, c.SchoolName, c.SchoolShortName, c.Name);

    private static RoommateCardResponse ToCard(RoommateProfile p, int score, DateTime now) => new(
        p.UserId, p.User.FullName, p.User.AvatarUrl, p.User.Gender, Age(p.User.DateOfBirth, now), Campus(p.Campus),
        p.BudgetMin, p.BudgetMax, p.MoveInDate, p.HasRoom, score);

    /// <summary>Xã/phường theo thứ tự người dùng chọn.</summary>
    private static List<RoommateWardSummary> Wards(RoommateProfile p, List<Ward> wards) => p.PreferredWardIds
        .Select(id => wards.FirstOrDefault(w => w.Id == id)).OfType<Ward>()
        .Select(w => new RoommateWardSummary(w.Id, w.Name, w.ProvinceName)).ToList();

    private static string? ProvinceName(RoommateProfile p, List<Ward> wards) =>
        p.Campus?.Ward?.ProvinceName ?? wards.FirstOrDefault()?.ProvinceName;

    private async Task<MyRoommateProfileResponse> ToMineAsync(RoommateProfile p, CancellationToken ct)
    {
        var wards = await roommates.GetWardsAsync(p.PreferredWardIds, ct);
        return new MyRoommateProfileResponse(
            p.UserId, p.IsActive, p.SuspendedAt is not null, Campus(p.Campus), p.ProvinceCode, ProvinceName(p, wards), Wards(p, wards),
            p.BudgetMin, p.BudgetMax, p.MoveInDate, p.PreferredGender, p.SleepSchedule, p.Cleanliness, p.NoiseTolerance, p.Smokes,
            p.HasPet, p.AcceptsPet, p.GuestFrequency, p.Bio, p.HasRoom, p.RoomId, p.TenancyId, p.DeactivatedAt, p.CreatedAt, p.UpdatedAt);
    }
}
