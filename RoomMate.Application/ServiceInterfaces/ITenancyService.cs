using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;

namespace RoomMate.Application.ServiceInterfaces;

/// <summary>FR-TEN-01 đến FR-TEN-07: lượt thuê, thành viên, lời mời, phòng tự quản.</summary>
public interface ITenancyService
{
    Task<TenancyResponse> CreateForRoomAsync(Guid landlordId, Guid roomId, CreateTenancyRequest request, CancellationToken ct);

    Task<TenancyResponse> CreateSelfManagedAsync(Guid userId, CreateSelfManagedTenancyRequest request, CancellationToken ct);

    /// <summary>FR-TEN-05: lượt thuê đang hoạt động của người đăng nhập (404 NO_ACTIVE_TENANCY nếu chưa có).</summary>
    Task<TenancyResponse> GetMineAsync(Guid userId, CancellationToken ct);

    Task<TenancyResponse> GetAsync(Guid userId, Guid tenancyId, CancellationToken ct);

    Task<List<LandlordTenancyGroup>> GetLandlordTenanciesAsync(Guid landlordId, Guid? propertyId, CancellationToken ct);

    Task<List<TenancyInvitationResponse>> GetInvitationsAsync(Guid userId, CancellationToken ct);

    Task<TenancyResponse> InviteAsync(Guid actorId, Guid tenancyId, InviteTenancyMemberRequest request, CancellationToken ct);

    Task<TenancyResponse> AcceptAsync(Guid userId, Guid memberId, CancellationToken ct);

    Task DeclineAsync(Guid userId, Guid memberId, CancellationToken ct);

    Task<TenancyResponse> JoinByCodeAsync(Guid userId, JoinTenancyRequest request, CancellationToken ct);

    Task<TenancyResponse> AddTemporaryAsync(Guid actorId, Guid tenancyId, AddTemporaryMemberRequest request, CancellationToken ct);

    Task<TenancyResponse> RegenerateInviteCodeAsync(Guid actorId, Guid tenancyId, CancellationToken ct);

    Task<TenancyResponse> ChangeRepresentativeAsync(Guid actorId, Guid tenancyId, ChangeRepresentativeRequest request, CancellationToken ct);

    Task<TenancyResponse> LeaveAsync(Guid actorId, Guid tenancyId, Guid memberId, LeaveTenancyRequest request, CancellationToken ct);

    Task<TenancyResponse> EndAsync(Guid actorId, Guid tenancyId, EndTenancyRequest request, CancellationToken ct);
}
