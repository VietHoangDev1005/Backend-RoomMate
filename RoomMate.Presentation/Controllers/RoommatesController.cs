using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;
using RoomMate.Domain.Enums;

namespace RoomMate.Presentation.Controllers;

/// <summary>
/// Tìm bạn ở ghép (FR-RM-01 đến FR-RM-08), chỉ người thuê. Không trả số điện thoại, email, ngày sinh (BR-45). Lời mời được chấp nhận
/// thành cuộc chat bình thường ở /api/conversations/{conversationId}; chặn và báo cáo dùng /api/users/{id}/block và /api/reports
/// (targetType = RoommateProfile, targetId = userId của chủ hồ sơ).
/// </summary>
[ApiController]
[Authorize(Roles = UserRole.Tenant)]
[Route("api/roommates")]
public sealed class RoommatesController(IRoommateService roommates) : ControllerBase
{
    /// <summary>Hồ sơ ở ghép của mình (kèm isActive, isSuspended, updatedAt); chưa có thì 404.</summary>
    [HttpGet("profile")]
    [ProducesResponseType<MyRoommateProfileResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetProfile(CancellationToken ct) => Ok(await roommates.GetMineAsync(UserId(), ct));

    /// <summary>
    /// Tạo (201) hoặc sửa (200) hồ sơ: { campusId?, preferredWardIds[] (≤ 5), budgetMin, budgetMax, moveInDate, preferredGender,
    /// sleepSchedule, cleanliness, noiseTolerance, smokes, hasPet, acceptsPet, guestFrequency, bio?, roomId? | tenancyId? }.
    /// Cần ảnh đại diện và giới tính trong hồ sơ người dùng (409 PROFILE_INCOMPLETE).
    /// </summary>
    [HttpPut("profile")]
    [ProducesResponseType<MyRoommateProfileResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<MyRoommateProfileResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> SaveProfile(RoommateProfileRequest request, CancellationToken ct)
    {
        var (profile, created) = await roommates.SaveAsync(UserId(), request, ct);
        return created ? StatusCode(StatusCodes.Status201Created, profile) : Ok(profile);
    }

    /// <summary>Bật hoặc tắt hồ sơ: { isActive }.</summary>
    [HttpPatch("profile/active")]
    [ProducesResponseType<MyRoommateProfileResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> SetActive(RoommateActiveRequest request, CancellationToken ct) =>
        Ok(await roommates.SetActiveAsync(UserId(), request, ct));

    /// <summary>Gợi ý (qua lọc cứng), điểm cao nhất trước, 20 mỗi trang. Cần hồ sơ đang bật (409 ROOMMATE_PROFILE_REQUIRED).</summary>
    [HttpGet("suggestions")]
    [ProducesResponseType<PagedResponse<RoommateCardResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Suggestions([FromQuery] Guid? campusId, [FromQuery] long? budgetMin, [FromQuery] long? budgetMax,
        [FromQuery] bool? hasRoom, [FromQuery] int page = 1, CancellationToken ct = default) =>
        Ok(await roommates.GetSuggestionsAsync(UserId(), new RoommateSuggestionQuery(campusId, budgetMin, budgetMax, hasRoom, page), ct));

    /// <summary>Lời mời đang chờ: box = received (mặc định) | sent.</summary>
    [HttpGet("invitations")]
    [ProducesResponseType<List<RoommateInvitationResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Invitations([FromQuery] string? box, CancellationToken ct) =>
        Ok(await roommates.GetInvitationsAsync(UserId(), box, ct));

    /// <summary>Người nhận chấp nhận; trả conversationId để mở chat.</summary>
    [HttpPost("invitations/{conversationId:guid}/accept")]
    [ProducesResponseType<RoommateInvitationActionResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Accept(Guid conversationId, CancellationToken ct) =>
        Ok(await roommates.AcceptAsync(UserId(), conversationId, ct));

    [HttpPost("invitations/{conversationId:guid}/decline")]
    [ProducesResponseType<RoommateInvitationActionResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Decline(Guid conversationId, CancellationToken ct) =>
        Ok(await roommates.DeclineAsync(UserId(), conversationId, ct));

    /// <summary>Người gửi hủy lời mời đang chờ.</summary>
    [HttpPost("invitations/{conversationId:guid}/cancel")]
    [ProducesResponseType<RoommateInvitationActionResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Cancel(Guid conversationId, CancellationToken ct) =>
        Ok(await roommates.CancelAsync(UserId(), conversationId, ct));

    /// <summary>Những người mình đã ẩn khỏi gợi ý.</summary>
    [HttpGet("hidden")]
    [ProducesResponseType<List<HiddenRoommateResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Hidden(CancellationToken ct) => Ok(await roommates.GetHiddenAsync(UserId(), ct));

    /// <summary>Hồ sơ của một người kèm điểm hợp nhau và 8 dòng chi tiết.</summary>
    [HttpGet("{userId:guid}")]
    [ProducesResponseType<RoommateDetailResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Detail(Guid userId, CancellationToken ct) => Ok(await roommates.GetDetailAsync(UserId(), userId, ct));

    /// <summary>Mời ở ghép: { message? (≤ 500 ký tự) }.</summary>
    [HttpPost("{userId:guid}/invitations")]
    [ProducesResponseType<RoommateInvitationResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Invite(Guid userId, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RoommateInvitationRequest? request,
        CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await roommates.InviteAsync(UserId(), userId, request ?? new RoommateInvitationRequest(null), ct));

    /// <summary>Ẩn hồ sơ người này khỏi gợi ý của mình.</summary>
    [HttpPost("{userId:guid}/hide")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> Hide(Guid userId, CancellationToken ct)
    {
        await roommates.HideAsync(UserId(), userId, ct);
        return NoContent();
    }

    [HttpDelete("{userId:guid}/hide")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> Unhide(Guid userId, CancellationToken ct)
    {
        await roommates.UnhideAsync(UserId(), userId, ct);
        return NoContent();
    }

    private Guid UserId() => Guid.Parse(User.FindFirst("sub")!.Value);
}
