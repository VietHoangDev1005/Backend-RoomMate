using RoomMate.Domain.Entities;

namespace RoomMate.Application.RepositoryInterfaces;

/// <summary>
/// Bộ lọc khi tìm hồ sơ qua lọc cứng BR-42 với một hồ sơ gốc. CampusId, BudgetMin/BudgetMax, HasRoom: bộ lọc thêm của gợi ý (FR-RM-03).
/// HiddenByCandidate = false (gợi ý): loại người mà chủ hồ sơ gốc đã ẩn; true (job FR-RM-08, hồ sơ gốc là hồ sơ mới, kết quả là
/// người nhận thông báo): loại người đã ẩn hồ sơ gốc. Limit: tối đa bao nhiêu hồ sơ, cập nhật gần nhất trước.
/// </summary>
public record RoommateMatchFilter(
    Guid? CampusId = null, long? BudgetMin = null, long? BudgetMax = null, bool? HasRoom = null, bool HiddenByCandidate = false, int Limit = 2000);

/// <summary>
/// Hồ sơ ở ghép, lời mời (conversations type = Roommate), ẩn hồ sơ (user_blocks kind = HideRoommate) - FR-RM-01 đến FR-RM-08.
/// "Đang hiển thị": hồ sơ đang bật, không bị tạm ẩn, chủ hồ sơ không bị khóa và chưa xóa tài khoản.
/// Mọi RoommateProfile trả về đều kèm User và Campus.
/// </summary>
public interface IRoommateRepository
{
    // ----- Hồ sơ -----

    /// <summary>Hồ sơ của người dùng (kể cả đang tắt, tạm ẩn), có theo dõi thay đổi; Campus kèm Ward.</summary>
    Task<RoommateProfile?> GetProfileAsync(Guid userId, CancellationToken ct);

    void AddProfile(RoommateProfile profile);

    /// <summary>Hồ sơ đang hiển thị, không theo dõi thay đổi.</summary>
    Task<RoommateProfile?> GetVisibleProfileAsync(Guid userId, CancellationToken ct);

    /// <summary>Các xã/phường theo id (kể cả đã ngừng dùng).</summary>
    Task<List<Ward>> GetWardsAsync(IReadOnlyCollection<int> ids, CancellationToken ct);

    /// <summary>
    /// BR-42 làm trong database: hồ sơ đang hiển thị khác <paramref name="profile"/>, qua đủ ba điều kiện lọc cứng với nó,
    /// không có Block giữa hai người (cả hai chiều), không bị ẩn (xem <see cref="RoommateMatchFilter.HiddenByCandidate"/>).
    /// <paramref name="profile"/> phải kèm User.
    /// </summary>
    Task<List<RoommateProfile>> FindMatchesAsync(RoommateProfile profile, RoommateMatchFilter filter, CancellationToken ct);

    /// <summary>FR-RM-06: phòng đang hiển thị công khai (BR-20: đã duyệt, còn trống hoặc sắp trống, chủ trọ không bị khóa), kèm dãy trọ và xã/phường.</summary>
    Task<Room?> GetPublicRoomAsync(Guid roomId, CancellationToken ct);

    /// <summary>FR-RM-06: lượt thuê đang hoạt động mà người dùng là thành viên đang ở; kèm phòng (nếu còn), dãy trọ, xã/phường, chủ trọ.</summary>
    Task<Tenancy?> GetMemberTenancyAsync(Guid tenancyId, Guid userId, CancellationToken ct);

    // ----- Chặn, ẩn -----

    /// <summary>BR-31: một trong hai người đang chặn người kia (Block).</summary>
    Task<bool> IsBlockedEitherWayAsync(Guid a, Guid b, CancellationToken ct);

    /// <summary>FR-RM-07: <paramref name="hiderId"/> đã ẩn hồ sơ của <paramref name="targetId"/>.</summary>
    Task<bool> IsHiddenAsync(Guid hiderId, Guid targetId, CancellationToken ct);

    /// <summary>Ẩn lại người đã ẩn: không lỗi.</summary>
    Task HideAsync(Guid hiderId, Guid targetId, DateTime now, CancellationToken ct);

    Task UnhideAsync(Guid hiderId, Guid targetId, CancellationToken ct);

    /// <summary>Người đã ẩn, mới nhất trước; kèm Blocked (cả tài khoản đã xóa).</summary>
    Task<List<UserBlock>> GetHiddenAsync(Guid hiderId, CancellationToken ct);

    // ----- Lời mời -----

    /// <summary>Hội thoại ở ghép Pending hoặc Accepted giữa hai người (không phân biệt ai mời), không theo dõi thay đổi.</summary>
    Task<List<Conversation>> GetOpenPairAsync(Guid a, Guid b, CancellationToken ct);

    /// <summary>BR-44: số lời mời còn hạn người này đã gửi và đang chờ.</summary>
    Task<int> CountPendingSentAsync(Guid senderId, DateTime now, CancellationToken ct);

    /// <summary>BR-44: lần gần nhất <paramref name="recipientId"/> từ chối lời mời của <paramref name="senderId"/>.</summary>
    Task<DateTime?> GetLastDeclinedAtAsync(Guid senderId, Guid recipientId, CancellationToken ct);

    /// <summary>
    /// Thêm lời mời và lưu ngay. false khi unique index ux_conversations_roommate_pair chặn (hai người mời nhau cùng lúc,
    /// hoặc cặp đã có lời mời đang chờ / đã kết nối).
    /// </summary>
    Task<bool> TryAddInvitationAsync(Conversation invitation, CancellationToken ct);

    /// <summary>Hội thoại ở ghép kèm UserA, UserB (null nếu đã xóa tài khoản), không theo dõi thay đổi.</summary>
    Task<Conversation?> GetInvitationAsync(Guid conversationId, CancellationToken ct);

    /// <summary>
    /// Chuyển lời mời đang Pending sang <paramref name="status"/> trong một câu lệnh (hai request cùng lúc chỉ một request thành công).
    /// Accepted, Declined ghi responded_at; Accepted ghi thêm last_message_at.
    /// </summary>
    Task<bool> TransitionAsync(Guid conversationId, string status, DateTime now, CancellationToken ct);

    /// <summary>Cả hai người đã xem tới tin nhắn này (tin đầu tiên chép từ lời nhắn của lời mời).</summary>
    Task MarkBothReadAsync(Guid conversationId, long messageId, CancellationToken ct);

    /// <summary>
    /// Lời mời còn hạn đang chờ mà người dùng nhận (<paramref name="received"/>) hoặc đã gửi, mới nhất trước. Bỏ lời mời mà người kia
    /// đã xóa tài khoản, bị khóa, hoặc giữa hai người có Block. UserA, UserB kèm RoommateProfile và Campus.
    /// </summary>
    Task<List<Conversation>> GetPendingInvitationsAsync(Guid userId, bool received, DateTime now, CancellationToken ct);

    /// <summary>BR-44: lời mời Pending đã quá request_expires_at chuyển Expired.</summary>
    Task<int> ExpireInvitationsAsync(DateTime now, CancellationToken ct);

    // ----- Job (BR-41, FR-RM-08) -----

    /// <summary>Hồ sơ đang bật có updated_at ≤ <paramref name="updatedBefore"/>.</summary>
    Task<List<Guid>> GetStaleProfileIdsAsync(DateTime updatedBefore, CancellationToken ct);

    /// <summary>Tắt hồ sơ nếu vẫn đang bật và vẫn chưa cập nhật từ <paramref name="updatedBefore"/>; false nếu người dùng vừa cập nhật.</summary>
    Task<bool> DeactivateStaleAsync(Guid userId, DateTime updatedBefore, DateTime now, CancellationToken ct);

    /// <summary>
    /// Hồ sơ đang bật có updated_at ≤ <paramref name="updatedBefore"/> mà chưa có thông báo loại <paramref name="notificationType"/>
    /// nào tạo sau updated_at (mỗi chu kỳ 60 ngày nhắc một lần, không cần thêm cột).
    /// </summary>
    Task<List<Guid>> GetProfilesToRemindAsync(DateTime updatedBefore, string notificationType, CancellationToken ct);

    /// <summary>FR-RM-08: hồ sơ đang hiển thị được tạo hoặc cập nhật (gồm bật lại) từ <paramref name="since"/>.</summary>
    Task<List<RoommateProfile>> GetNewProfilesAsync(DateTime since, CancellationToken ct);

    /// <summary>Thời điểm thông báo loại <paramref name="notificationType"/> gần nhất của từng người (người chưa có thì không có trong kết quả).</summary>
    Task<Dictionary<Guid, DateTime>> GetLastNotificationAtAsync(IReadOnlyCollection<Guid> userIds, string notificationType, CancellationToken ct);
}
