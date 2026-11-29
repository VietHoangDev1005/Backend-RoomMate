using RoomMate.Domain.Entities;

namespace RoomMate.Application.RepositoryInterfaces;

/// <summary>Lượt thuê và thành viên (FR-TEN, BR-50 đến BR-54, BR-59).</summary>
public interface ITenancyRepository
{
    /// <summary>Phòng của chủ trọ (chưa xóa), kèm dãy trọ; có theo dõi thay đổi để chuyển trạng thái phòng.</summary>
    Task<Room?> GetLandlordRoomAsync(Guid roomId, Guid landlordId, CancellationToken ct);

    Task<bool> RoomHasActiveTenancyAsync(Guid roomId, CancellationToken ct);

    /// <summary>BR-51: người này đang ở một lượt thuê nào đó.</summary>
    Task<bool> IsActiveMemberAsync(Guid userId, CancellationToken ct);

    /// <summary>Kèm phòng, dãy trọ, chủ trọ, mọi thành viên và tài khoản, hội thoại nhóm; có theo dõi thay đổi.</summary>
    Task<Tenancy?> GetAsync(Guid id, CancellationToken ct);

    Task<Tenancy?> GetByInviteCodeAsync(string code, CancellationToken ct);

    /// <summary>Lượt thuê đang hoạt động mà người này đang ở.</summary>
    Task<Guid?> GetActiveTenancyIdAsync(Guid userId, CancellationToken ct);

    Task<bool> InviteCodeExistsAsync(string code, CancellationToken ct);

    /// <summary>Lời mời còn hạn gửi tới người này: theo tài khoản, email hoặc số điện thoại.</summary>
    Task<List<TenancyMember>> GetInvitationsAsync(Guid userId, string email, string? phone, DateTime now, CancellationToken ct);

    Task<List<Invoice>> GetRecentInvoicesAsync(Guid tenancyId, int count, CancellationToken ct);

    /// <summary>FR-TEN-07: lượt thuê đang hoạt động của chủ trọ, lọc theo dãy trọ.</summary>
    Task<List<Tenancy>> GetLandlordActiveAsync(Guid landlordId, Guid? propertyId, CancellationToken ct);

    /// <summary>Hóa đơn kỳ gần nhất (không tính hóa đơn đã hủy) của từng lượt thuê.</summary>
    Task<Dictionary<Guid, Invoice>> GetLatestInvoicesAsync(List<Guid> tenancyIds, CancellationToken ct);

    void Add(Tenancy tenancy);

    void AddMember(TenancyMember member);

    void RemoveMember(TenancyMember member);

    void AddReading(MeterReading reading);
}
