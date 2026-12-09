using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;

namespace RoomMate.Application.ServiceInterfaces;

/// <summary>Kết quả một lượt chạy job ở ghép (hiện ở /api/admin/jobs).</summary>
public record RoommateJobResult(int ExpiredInvitations, int ExpiryReminders, int Deactivated, int MatchNotifications);

/// <summary>
/// Tìm bạn ở ghép (FR-RM-01 đến FR-RM-08, BR-40 đến BR-45). Chỉ người thuê dùng. Hồ sơ ở ghép không bao giờ lộ số điện thoại,
/// email, ngày sinh (BR-45). Hồ sơ không xem được (đang tắt, tạm ẩn, có chặn, đã ẩn) đều trả 404 ROOMMATE_PROFILE_NOT_FOUND.
/// </summary>
public interface IRoommateService
{
    /// <summary>FR-RM-01: hồ sơ của mình; chưa có thì 404 ROOMMATE_PROFILE_NOT_FOUND.</summary>
    Task<MyRoommateProfileResponse> GetMineAsync(Guid userId, CancellationToken ct);

    /// <summary>FR-RM-01, FR-RM-06, BR-40: tạo (Created = true) hoặc sửa hồ sơ. Sửa làm mới mốc 60 ngày nhưng không tự bật lại hồ sơ đang tắt.</summary>
    Task<(MyRoommateProfileResponse Profile, bool Created)> SaveAsync(Guid userId, RoommateProfileRequest request, CancellationToken ct);

    /// <summary>FR-RM-02: bật (kiểm tra lại BR-40, tính lại mốc 60 ngày) hoặc tắt hồ sơ.</summary>
    Task<MyRoommateProfileResponse> SetActiveAsync(Guid userId, RoommateActiveRequest request, CancellationToken ct);

    /// <summary>FR-RM-03: hồ sơ qua lọc cứng BR-42, điểm cao nhất trước, 20 mỗi trang. Người xem phải có hồ sơ đang bật, không bị tạm ẩn.</summary>
    Task<PagedResponse<RoommateCardResponse>> GetSuggestionsAsync(Guid userId, RoommateSuggestionQuery query, CancellationToken ct);

    /// <summary>FR-RM-04: hồ sơ công khai của người khác kèm điểm và 8 dòng chi tiết; không bắt buộc qua lọc cứng.</summary>
    Task<RoommateDetailResponse> GetDetailAsync(Guid viewerId, Guid userId, CancellationToken ct);

    /// <summary>FR-RM-05, BR-44: gửi lời mời (cặp phải qua lọc cứng); báo người nhận.</summary>
    Task<RoommateInvitationResponse> InviteAsync(Guid senderId, Guid recipientId, RoommateInvitationRequest request, CancellationToken ct);

    /// <summary>FR-RM-05: lời mời đang chờ, box = received (mặc định) hoặc sent, mới nhất trước.</summary>
    Task<List<RoommateInvitationResponse>> GetInvitationsAsync(Guid userId, string? box, CancellationToken ct);

    /// <summary>Người nhận chấp nhận: hội thoại thành chat của hai người (BR-45), báo người mời.</summary>
    Task<RoommateInvitationActionResponse> AcceptAsync(Guid userId, Guid conversationId, CancellationToken ct);

    /// <summary>Người nhận từ chối (không báo người mời); người mời phải chờ 30 ngày mới mời lại được.</summary>
    Task<RoommateInvitationActionResponse> DeclineAsync(Guid userId, Guid conversationId, CancellationToken ct);

    /// <summary>Người mời hủy lời mời đang chờ.</summary>
    Task<RoommateInvitationActionResponse> CancelAsync(Guid userId, Guid conversationId, CancellationToken ct);

    /// <summary>FR-RM-07: ẩn hồ sơ của một người khỏi gợi ý của mình (ẩn lại không lỗi).</summary>
    Task HideAsync(Guid userId, Guid targetUserId, CancellationToken ct);

    Task UnhideAsync(Guid userId, Guid targetUserId, CancellationToken ct);

    Task<List<HiddenRoommateResponse>> GetHiddenAsync(Guid userId, CancellationToken ct);

    /// <summary>
    /// Job mỗi giờ: lời mời quá 7 ngày chuyển Expired (BR-44); hồ sơ 60 ngày không cập nhật tự tắt, 57 ngày thì nhắc (BR-41);
    /// báo hồ sơ mới hợp từ 80 điểm, mỗi người tối đa một lần mỗi ngày (FR-RM-08).
    /// </summary>
    Task<RoommateJobResult> RunScheduledAsync(CancellationToken ct);
}
