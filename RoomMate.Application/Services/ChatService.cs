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

/// <summary>FR-CHAT-01 đến FR-CHAT-04, FR-TEN-06 (chat nhóm của lượt thuê), BR-30, BR-31, BR-36.</summary>
public sealed class ChatService(
    IChatRepository chat,
    IRoommateRepository roommates,
    IUserRepository users,
    IRealtimePublisher realtime,
    INotificationService notifications,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : IChatService
{
    public const string MessageEvent = "message";
    public const string ReadEvent = "read";
    public const int MaxPageSize = 100;

    /// <summary>BR-36: tin phòng có báo cáo đang mở từ chừng này người khác nhau thì tự chuyển Tạm ẩn chờ Admin xử lý.</summary>
    public const int AutoHideReporters = 5;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<(ConversationResponse Conversation, bool Created)> StartRoomInquiryAsync(Guid tenantId, Guid roomId, CancellationToken ct)
    {
        await EnsureActiveAsync(tenantId, ct);
        var existing = await chat.FindRoomInquiryAsync(roomId, tenantId, ct);
        if (existing is not null) return (await ToResponseAsync(existing, tenantId, ct), false);

        var room = await chat.GetChattableRoomAsync(roomId, ct) ?? throw new AppException(404, "ROOM_NOT_FOUND", "Room not found.");
        var now = Now();
        var conversation = new Conversation
        {
            Id = Guid.CreateVersion7(), Type = ConversationType.RoomInquiry, RoomId = room.Id,
            UserAId = tenantId, UserBId = room.Property.LandlordId, LastMessageAt = now, CreatedAt = now, UpdatedAt = now,
        };
        chat.AddConversation(conversation);
        // BR-30: cuộc chat tự đính kèm thẻ phòng ở đầu.
        chat.AddMessage(new Message
        {
            ConversationId = conversation.Id, Type = MessageType.RoomCard, Content = room.Title, ImageUrls = [], CreatedAt = now,
        });
        // Hai request cùng lúc: unique index ux_conversations_room_inquiry chặn bản thứ hai (409 qua ExceptionMiddleware).
        await unitOfWork.SaveChangesAsync(ct);
        return (await ToResponseAsync(await FindAsync(conversation.Id, tenantId, ct), tenantId, ct), true);
    }

    public async Task<List<ConversationResponse>> GetConversationsAsync(Guid userId, CancellationToken ct)
    {
        var items = await chat.GetConversationsAsync(userId, ct);
        var result = new List<ConversationResponse>();
        foreach (var item in items)
            result.Add(await ToResponseAsync(item.Conversation, userId, ct, item.LastMessage, item.UnreadCount));
        return result;
    }

    public async Task<ConversationResponse> GetConversationAsync(Guid userId, Guid conversationId, CancellationToken ct) =>
        await ToResponseAsync(await FindAsync(conversationId, userId, ct), userId, ct);

    public async Task<MessagePageResponse> GetMessagesAsync(Guid userId, Guid conversationId, long? before, int limit, CancellationToken ct)
    {
        await FindAsync(conversationId, userId, ct);
        limit = Math.Clamp(limit, 1, MaxPageSize);
        var messages = await chat.GetMessagesAsync(conversationId, before, limit, ct);
        return new MessagePageResponse(messages.Select(ToResponse).ToList(), messages.Count == limit ? messages[^1].Id : null);
    }

    public async Task<ChatMessageResponse> SendAsync(Guid userId, Guid conversationId, SendMessageRequest request, CancellationToken ct)
    {
        var (content, images) = ChatValidator.ValidateMessage(request);
        var sender = await EnsureActiveAsync(userId, ct);
        var conversation = await FindAsync(conversationId, userId, ct, includeUnacceptedRoommate: true);
        // BR-45: hai người chỉ chat được sau khi lời mời ở ghép được chấp nhận.
        if (IsUnacceptedRoommate(conversation))
            throw new AppException(403, "ROOMMATE_NOT_ACCEPTED", "You can chat once the roommate invitation is accepted.");
        var recipients = Recipients(conversation, userId);
        if (conversation.Type != ConversationType.Household)
        {
            // BR-31: người bị chặn không gửi được tin cho người chặn.
            if (await chat.IsBlockedAsync(recipients[0], userId, ct))
                throw new AppException(403, "BLOCKED_BY_USER", "You cannot send messages to this user.");
            if (conversation.UserA?.DeletedAt is not null || conversation.UserB?.DeletedAt is not null)
                throw new AppException(409, "USER_DELETED", "This user has deleted their account.");
        }

        var now = Now();
        var message = new Message
        {
            ConversationId = conversation.Id, SenderId = userId, Type = content is null ? MessageType.Image : MessageType.Text,
            Content = content, ImageUrls = images, CreatedAt = now,
        };
        chat.AddMessage(message);
        conversation.LastMessageAt = now;
        conversation.UpdatedAt = now;
        await unitOfWork.SaveChangesAsync(ct);

        // Người gửi đã xem tin của chính mình.
        SetLastRead(conversation, userId, message.Id);
        await unitOfWork.SaveChangesAsync(ct);

        var response = ToResponse(message);
        await realtime.SendToUserAsync(userId, MessageEvent, response, ct);
        var preview = content ?? "📷";
        foreach (var recipientId in recipients)
        {
            await realtime.SendToUserAsync(recipientId, MessageEvent, response, ct);
            // FR-CHAT-03: chỉ đẩy khi người nhận không mở app (đang mở thì đã nhận realtime).
            if (!realtime.IsOnline(recipientId))
                await notifications.PushOnlyAsync(recipientId, NotificationType.NewMessage,
                    new Dictionary<string, string> { ["name"] = sender.FullName, ["message"] = preview.Length > 120 ? preview[..120] + "..." : preview },
                    new Dictionary<string, string> { ["conversationId"] = conversation.Id.ToString() }, ct);
        }

        return response;
    }

    public async Task<ConversationResponse> MarkReadAsync(Guid userId, Guid conversationId, MarkConversationReadRequest request, CancellationToken ct)
    {
        var conversation = await FindAsync(conversationId, userId, ct);
        if (request.LastMessageId is not { } messageId || !await chat.MessageBelongsToAsync(messageId, conversation.Id, ct))
            throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.")
            { Errors = new Dictionary<string, string[]> { ["lastMessageId"] = ["Send the id of a message in this conversation."] } };

        // Không lùi mốc đã xem (client gửi trễ thứ tự).
        if (messageId > (MyLastRead(conversation, userId) ?? 0))
        {
            SetLastRead(conversation, userId, messageId);
            await unitOfWork.SaveChangesAsync(ct);
            foreach (var other in Recipients(conversation, userId))
                await realtime.SendToUserAsync(other, ReadEvent, new ReadReceiptEvent(conversation.Id, userId, messageId), ct);
        }

        return await ToResponseAsync(conversation, userId, ct);
    }

    public async Task BlockAsync(Guid userId, Guid targetUserId, CancellationToken ct)
    {
        if (userId == targetUserId)
            throw new AppException(400, "VALIDATION_FAILED", "You cannot block yourself.");
        if (await users.GetByIdAsync(targetUserId, ct) is null) throw new AppException(404, "USER_NOT_FOUND", "User not found.");
        await chat.BlockAsync(userId, targetUserId, Now(), ct);
    }

    public Task UnblockAsync(Guid userId, Guid targetUserId, CancellationToken ct) => chat.UnblockAsync(userId, targetUserId, ct);

    public async Task<List<BlockedUserResponse>> GetBlocksAsync(Guid userId, CancellationToken ct) =>
        (await chat.GetBlocksAsync(userId, ct)).Select(b => new BlockedUserResponse(Person(b.Blocked), b.CreatedAt)).ToList();

    public async Task<ReportResponse> ReportAsync(Guid userId, CreateReportRequest request, CancellationToken ct)
    {
        var (type, targetId, reason, description) = ChatValidator.ValidateReport(request);
        await EnsureActiveAsync(userId, ct);
        await EnsureReportableAsync(userId, type, targetId, ct);
        // Một dạng id duy nhất để đếm đúng số người báo cáo cùng hồ sơ (BR-36).
        if (type == ReportTargetType.RoommateProfile) targetId = Guid.Parse(targetId).ToString();
        if (await chat.HasOpenReportAsync(userId, type, targetId, ct))
            throw new AppException(409, "REPORT_EXISTS", "You already have an open report for this.");

        var now = Now();
        var report = new Report
        {
            Id = Guid.CreateVersion7(), ReporterId = userId, TargetType = type, TargetId = targetId, Reason = reason,
            Description = description, Status = ReportStatus.Open, CreatedAt = now, UpdatedAt = now,
        };
        chat.AddReport(report);
        await unitOfWork.SaveChangesAsync(ct);
        if (type == ReportTargetType.Room) await AutoHideRoomAsync(Guid.Parse(targetId), now, ct);
        if (type == ReportTargetType.RoommateProfile) await AutoSuspendRoommateProfileAsync(Guid.Parse(targetId), now, ct);
        return new ReportResponse(report.Id, type, targetId, reason, report.Status, now);
    }

    // ----- Hỗ trợ -----

    /// <summary>
    /// BR-36: đủ người báo cáo thì ẩn tin, báo chủ trọ. ReviewedById = null đánh dấu tin do hệ thống ẩn: Admin bỏ qua báo cáo
    /// thì tin tự mở lại (xem AdminReportService).
    /// </summary>
    private async Task AutoHideRoomAsync(Guid roomId, DateTime now, CancellationToken ct)
    {
        if (await chat.CountOpenReportersAsync(ReportTargetType.Room, roomId.ToString(), ct) < AutoHideReporters) return;
        var room = await chat.GetReportableRoomAsync(roomId, ct);
        if (room is not { ApprovalStatus: ApprovalStatus.Approved }) return;

        room.ApprovalStatus = ApprovalStatus.Suspended;
        room.ReviewedAt = now;
        room.ReviewedById = null;
        await unitOfWork.SaveChangesAsync(ct);
        await notifications.NotifyAsync(room.Property.LandlordId, NotificationType.ListingSuspended,
            new Dictionary<string, string> { ["room"] = room.Title, ["reason"] = "reported by several users, waiting for review" },
            new Dictionary<string, string> { ["roomId"] = room.Id.ToString() }, ct);
    }

    /// <summary>
    /// BR-36: hồ sơ ở ghép có báo cáo đang mở từ đủ người khác nhau thì tự tạm ẩn (suspended_at). Người dùng không tự gỡ được;
    /// Admin/Staff bỏ qua báo cáo thì hồ sơ hiện lại (xem AdminReportService).
    /// </summary>
    private async Task AutoSuspendRoommateProfileAsync(Guid ownerId, DateTime now, CancellationToken ct)
    {
        if (await chat.CountOpenReportersAsync(ReportTargetType.RoommateProfile, ownerId.ToString(), ct) < AutoHideReporters) return;
        var profile = await roommates.GetProfileAsync(ownerId, ct);
        if (profile is not { SuspendedAt: null }) return;
        profile.SuspendedAt = now;
        await unitOfWork.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Chỉ báo cáo được thứ mình thấy: hội thoại hoặc tin nhắn mình tham gia, tin phòng và đánh giá đang hiển thị, người dùng khác còn tồn tại,
    /// hồ sơ ở ghép đang hiển thị của người khác mà chủ hồ sơ không chặn mình (BR-31).
    /// </summary>
    private async Task EnsureReportableAsync(Guid userId, string type, string targetId, CancellationToken ct)
    {
        var found = type switch
        {
            ReportTargetType.Conversation => Guid.TryParse(targetId, out var cid) && await IsParticipantAsync(cid),
            ReportTargetType.Message => long.TryParse(targetId, out var mid)
                && await chat.GetMessageConversationIdAsync(mid, ct) is { } conversationId && await IsParticipantAsync(conversationId),
            // Tin đang hiển thị của người khác; đánh giá đang hiển thị của người khác.
            ReportTargetType.Room => Guid.TryParse(targetId, out var rid)
                && await chat.GetReportableRoomAsync(rid, ct) is { ApprovalStatus: ApprovalStatus.Approved } room && room.Property.LandlordId != userId,
            ReportTargetType.Review => Guid.TryParse(targetId, out var vid)
                && await chat.GetVisibleReviewAsync(vid, ct) is { } review && review.ReviewerId != userId,
            ReportTargetType.RoommateProfile => Guid.TryParse(targetId, out var pid) && pid != userId
                && await roommates.GetVisibleProfileAsync(pid, ct) is not null && !await chat.IsBlockedAsync(pid, userId, ct),
            _ => Guid.TryParse(targetId, out var uid) && uid != userId && await users.GetByIdAsync(uid, ct) is not null,
        };
        if (!found) throw new AppException(404, "REPORT_TARGET_NOT_FOUND", "The reported item was not found.");

        async Task<bool> IsParticipantAsync(Guid id) => await chat.GetConversationAsync(id, ct) is { } c && IsParticipant(c, userId);
    }

    private async Task<User> EnsureActiveAsync(Guid userId, CancellationToken ct)
    {
        var user = await users.GetByIdAsync(userId, ct) ?? throw new AppException(401, "UNAUTHORIZED", "Please sign in again.");
        if (user.Status == UserStatus.Locked)
            throw new AppException(403, "ACCOUNT_LOCKED", $"Your account has been locked. Reason: {user.LockReason}");
        return user;
    }

    /// <summary>
    /// Hội thoại mình tham gia. Lời mời ở ghép chưa được chấp nhận coi như không có (BR-45: chỉ xem qua /api/roommates/invitations),
    /// trừ khi <paramref name="includeUnacceptedRoommate"/> để gửi tin trả lỗi 403 rõ ràng.
    /// </summary>
    private async Task<Conversation> FindAsync(Guid conversationId, Guid userId, CancellationToken ct, bool includeUnacceptedRoommate = false)
    {
        var conversation = await chat.GetConversationAsync(conversationId, ct);
        return conversation is not null && IsParticipant(conversation, userId) && (includeUnacceptedRoommate || !IsUnacceptedRoommate(conversation))
            ? conversation
            : throw new AppException(404, "CONVERSATION_NOT_FOUND", "Conversation not found.");
    }

    private static bool IsUnacceptedRoommate(Conversation c) =>
        c.Type == ConversationType.Roommate && c.RequestStatus != RoommateRequestStatus.Accepted;

    private static Guid Other(Conversation c, Guid userId) => c.UserAId == userId ? c.UserBId!.Value : c.UserAId!.Value;

    /// <summary>FR-TEN-06: chat nhóm chỉ gồm thành viên có tài khoản đang ở (không có chủ trọ, người đã rời không đọc được nữa).</summary>
    private static TenancyMember? Member(Conversation c, Guid userId) =>
        c.Tenancy?.TenancyMembers.FirstOrDefault(m => m.UserId == userId && m.Status == TenancyMemberStatus.Active);

    private static bool IsParticipant(Conversation c, Guid userId) =>
        c.Type == ConversationType.Household ? Member(c, userId) is not null : c.UserAId == userId || c.UserBId == userId;

    /// <summary>Những người nhận tin của mình trong hội thoại.</summary>
    private static List<Guid> Recipients(Conversation c, Guid userId) => c.Type == ConversationType.Household
        ? c.Tenancy!.TenancyMembers.Where(m => m.Status == TenancyMemberStatus.Active && m.UserId is { } id && id != userId)
            .Select(m => m.UserId!.Value).ToList()
        : [Other(c, userId)];

    private static long? MyLastRead(Conversation c, Guid userId) => c.Type == ConversationType.Household
        ? Member(c, userId)?.LastReadMessageId
        : c.UserAId == userId ? c.UserALastReadId : c.UserBLastReadId;

    private static void SetLastRead(Conversation c, Guid userId, long messageId)
    {
        if (c.Type == ConversationType.Household) Member(c, userId)!.LastReadMessageId = messageId;
        else if (c.UserAId == userId) c.UserALastReadId = messageId;
        else c.UserBLastReadId = messageId;
    }

    private DateTime Now() => timeProvider.GetUtcNow().UtcDateTime;

    private async Task<ConversationResponse> ToResponseAsync(Conversation c, Guid userId, CancellationToken ct,
        Message? last = null, int? unread = null)
    {
        if (c.Type == ConversationType.Household)
        {
            last ??= await chat.GetLastMessageAsync(c.Id, ct);
            unread ??= await chat.CountUnreadAsync(c.Id, userId, MyLastRead(c, userId), ct);
            var members = c.Tenancy!.TenancyMembers.Where(m => m.Status == TenancyMemberStatus.Active && m.User is not null)
                .OrderBy(m => m.CreatedAt).Select(m => Person(m.User!)).ToList();
            return new ConversationResponse(c.Id, c.Type, null, null, last is null ? null : ToResponse(last), unread.Value,
                MyLastRead(c, userId), null, false, false, c.LastMessageAt, c.CreatedAt,
                new HouseholdSummary(c.Tenancy.Id, c.Tenancy.DisplayName, members));
        }

        var otherId = Other(c, userId);
        var other = c.UserAId == userId ? c.UserB : c.UserA;
        last ??= await chat.GetLastMessageAsync(c.Id, ct);
        unread ??= await chat.CountUnreadAsync(c.Id, userId, MyLastRead(c, userId), ct);

        ChatRoomCard? card = null;
        if (c.Room is { } room)
        {
            var openable = room.DeletedAt is null && room.ApprovalStatus == ApprovalStatus.Approved && room.Status != RoomStatus.Hidden;
            var cover = (JsonSerializer.Deserialize<List<ValidRoomImage>>(room.Images, Json) ?? []).FirstOrDefault()?.Url;
            card = new ChatRoomCard(room.Id, room.Title, cover, room.MonthlyRent, room.Status, openable);
        }

        return new ConversationResponse(
            c.Id, c.Type, card, Person(other!), last is null ? null : ToResponse(last), unread.Value,
            MyLastRead(c, userId), c.UserAId == userId ? c.UserBLastReadId : c.UserALastReadId,
            await chat.IsBlockedAsync(userId, otherId, ct), await chat.IsBlockedAsync(otherId, userId, ct),
            c.LastMessageAt, c.CreatedAt);
    }

    // BR-08: tài khoản đã xóa hiện "Deleted user".
    internal static PersonSummary Person(User u) =>
        new(u.Id, u.DeletedAt is null ? u.FullName : UserService.DeletedUserName, u.DeletedAt is null ? u.AvatarUrl : null);

    private static ChatMessageResponse ToResponse(Message m) =>
        new(m.Id, m.ConversationId, m.SenderId, m.Type, m.Content, m.ImageUrls, m.CreatedAt);
}
