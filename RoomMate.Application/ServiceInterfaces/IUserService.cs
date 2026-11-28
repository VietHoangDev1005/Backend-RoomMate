using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;

namespace RoomMate.Application.ServiceInterfaces;

public interface IUserService
{
    /// <summary>FR-AUTH-06: xem hồ sơ.</summary>
    Task<ProfileResponse> GetProfileAsync(Guid userId, CancellationToken ct);

    /// <summary>FR-AUTH-06: sửa hồ sơ (họ tên, số điện thoại, ảnh đại diện, giới tính, ngày sinh, ngôn ngữ, cơ sở trường).</summary>
    Task<ProfileResponse> UpdateProfileAsync(Guid userId, UpdateProfileRequest request, CancellationToken ct);

    /// <summary>FR-AUTH-07: null nếu chưa khai báo.</summary>
    Task<PayoutAccountResponse?> GetPayoutAccountAsync(Guid userId, CancellationToken ct);

    Task<PayoutAccountResponse> SavePayoutAccountAsync(Guid userId, PayoutAccountRequest request, CancellationToken ct);

    Task DeletePayoutAccountAsync(Guid userId, CancellationToken ct);

    /// <summary>FR-AUTH-09, BR-08: xóa mềm tài khoản.</summary>
    Task DeleteAccountAsync(Guid userId, DeleteAccountRequest request, CancellationToken ct);
}
