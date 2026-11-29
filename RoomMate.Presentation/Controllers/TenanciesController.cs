using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;
using RoomMate.Domain.Enums;

namespace RoomMate.Presentation.Controllers;

/// <summary>
/// FR-TEN-01 đến FR-TEN-07: lượt thuê. Người quản lý (chủ trọ của phòng hoặc người đại diện) mời, thêm, cho rời thành viên,
/// đổi người đại diện, tạo mã mời; chủ trọ kết thúc lượt thuê của phòng, người đại diện kết thúc phòng tự quản.
/// Chat nhóm của phòng dùng chung /api/conversations (Type = Household).
/// </summary>
[ApiController]
[Authorize]
public sealed class TenanciesController(ITenancyService tenancies) : ControllerBase
{
    // ---------- Chủ trọ ----------

    /// <summary>Tạo lượt thuê cho phòng: tiền thuê, cọc mặc định lấy từ phòng; chỉ số điện nước đầu kỳ; phòng chuyển Đã cho thuê.</summary>
    [HttpPost("api/landlord/rooms/{roomId:guid}/tenancy")]
    [Authorize(Roles = UserRole.Landlord)]
    [ProducesResponseType<TenancyResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateForRoom(Guid roomId, CreateTenancyRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await tenancies.CreateForRoomAsync(UserId(), roomId, request, ct));

    /// <summary>FR-TEN-07: lượt thuê đang hoạt động theo dãy trọ, kèm hóa đơn kỳ gần nhất.</summary>
    [HttpGet("api/landlord/tenancies")]
    [Authorize(Roles = UserRole.Landlord)]
    [ProducesResponseType<List<LandlordTenancyGroup>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> LandlordTenancies([FromQuery] Guid? propertyId, CancellationToken ct) =>
        Ok(await tenancies.GetLandlordTenanciesAsync(UserId(), propertyId, ct));

    // ---------- Người thuê ----------

    /// <summary>FR-TEN-02: phòng tự quản, người tạo là người đại diện.</summary>
    [HttpPost("api/tenancies")]
    [Authorize(Roles = UserRole.Tenant)]
    [ProducesResponseType<TenancyResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateSelfManaged(CreateSelfManagedTenancyRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await tenancies.CreateSelfManagedAsync(UserId(), request, ct));

    /// <summary>FR-TEN-05: "Phòng của tôi".</summary>
    [HttpGet("api/users/me/tenancy")]
    [ProducesResponseType<TenancyResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Mine(CancellationToken ct) => Ok(await tenancies.GetMineAsync(UserId(), ct));

    [HttpGet("api/users/me/tenancy-invitations")]
    [ProducesResponseType<List<TenancyInvitationResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Invitations(CancellationToken ct) => Ok(await tenancies.GetInvitationsAsync(UserId(), ct));

    [HttpPost("api/tenancy-invitations/{memberId:guid}/accept")]
    [ProducesResponseType<TenancyResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Accept(Guid memberId, CancellationToken ct) => Ok(await tenancies.AcceptAsync(UserId(), memberId, ct));

    [HttpPost("api/tenancy-invitations/{memberId:guid}/decline")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> Decline(Guid memberId, CancellationToken ct)
    {
        await tenancies.DeclineAsync(UserId(), memberId, ct);
        return NoContent();
    }

    /// <summary>Vào phòng bằng mã mời 6 ký tự (hiệu lực 48 giờ).</summary>
    [HttpPost("api/tenancies/join")]
    [ProducesResponseType<TenancyResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Join(JoinTenancyRequest request, CancellationToken ct) => Ok(await tenancies.JoinByCodeAsync(UserId(), request, ct));

    // ---------- Chung: thành viên hoặc chủ trọ của lượt thuê ----------

    [HttpGet("api/tenancies/{id:guid}")]
    [ProducesResponseType<TenancyResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) => Ok(await tenancies.GetAsync(UserId(), id, ct));

    /// <summary>Mời bằng { email } hoặc { phone }; kèm memberId để người đó gộp tài khoản vào thành viên tạm.</summary>
    [HttpPost("api/tenancies/{id:guid}/invitations")]
    [ProducesResponseType<TenancyResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Invite(Guid id, InviteTenancyMemberRequest request, CancellationToken ct) =>
        Ok(await tenancies.InviteAsync(UserId(), id, request, ct));

    /// <summary>Thành viên tạm chưa có tài khoản: { fullName, phone? }.</summary>
    [HttpPost("api/tenancies/{id:guid}/members")]
    [ProducesResponseType<TenancyResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> AddTemporary(Guid id, AddTemporaryMemberRequest request, CancellationToken ct) =>
        Ok(await tenancies.AddTemporaryAsync(UserId(), id, request, ct));

    /// <summary>Tạo mã mời mới (mã cũ hết hiệu lực).</summary>
    [HttpPost("api/tenancies/{id:guid}/invite-code")]
    [ProducesResponseType<TenancyResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> NewInviteCode(Guid id, CancellationToken ct) => Ok(await tenancies.RegenerateInviteCodeAsync(UserId(), id, ct));

    [HttpPut("api/tenancies/{id:guid}/representative")]
    [ProducesResponseType<TenancyResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ChangeRepresentative(Guid id, ChangeRepresentativeRequest request, CancellationToken ct) =>
        Ok(await tenancies.ChangeRepresentativeAsync(UserId(), id, request, ct));

    /// <summary>Tự rời, hoặc người quản lý cho thành viên rời / hủy lời mời; { leftOn? }.</summary>
    [HttpPost("api/tenancies/{id:guid}/members/{memberId:guid}/leave")]
    [ProducesResponseType<TenancyResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Leave(Guid id, Guid memberId, LeaveTenancyRequest request, CancellationToken ct) =>
        Ok(await tenancies.LeaveAsync(UserId(), id, memberId, request, ct));

    /// <summary>Kết thúc lượt thuê: { endDate? }; phòng chuyển Còn trống, mọi thành viên rời phòng.</summary>
    [HttpPost("api/tenancies/{id:guid}/end")]
    [ProducesResponseType<TenancyResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> End(Guid id, EndTenancyRequest request, CancellationToken ct) =>
        Ok(await tenancies.EndAsync(UserId(), id, request, ct));

    private Guid UserId() => Guid.Parse(User.FindFirst("sub")!.Value);
}
