namespace RoomMate.Domain.DTO.ResponseModel;

/// <summary>
/// Một thành viên. Status: Invited (lời mời đang chờ), Active (đang ở; UserId null là thành viên tạm), Left (đã rời).
/// InviteEmail, InvitePhone chỉ hiện cho người quản lý lượt thuê.
/// </summary>
public record TenancyMemberResponse(
    Guid Id, Guid? UserId, string DisplayName, string? AvatarUrl, string? Phone, bool IsRepresentative, string Status,
    string? InviteEmail, string? InvitePhone, DateTime? InviteExpiresAt, DateOnly? JoinedAt, DateOnly? LeftAt);

public record TenancyRoomSummary(Guid Id, string Title, Guid PropertyId, string PropertyName, string Address, short MaxOccupants);

/// <summary>Kỳ hóa đơn dạng "YYYY-MM".</summary>
public record InvoiceSummary(Guid Id, string Period, string Status, long TotalAmount, long PaidAmount, DateOnly? DueDate);

/// <summary>
/// Lượt thuê nhìn từ người đang đăng nhập (FR-TEN-05). Room null là phòng tự quản (BR-59).
/// CanManage: chủ trọ của phòng hoặc người đại diện. InviteCode chỉ hiện khi CanManage.
/// </summary>
public record TenancyResponse(
    Guid Id,
    string DisplayName,
    string? AddressText,
    TenancyRoomSummary? Room,
    LandlordSummary? Landlord,
    DateOnly StartDate,
    DateOnly? EndDate,
    long MonthlyRent,
    long Deposit,
    short BillingDay,
    short PaymentDueDays,
    string Status,
    int MaxMembers,
    int ActiveMembers,
    List<TenancyMemberResponse> Members,
    Guid? MyMemberId,
    bool CanManage,
    string? InviteCode,
    DateTime? InviteCodeExpiresAt,
    Guid? ConversationId,
    List<InvoiceSummary> RecentInvoices,
    DateTime CreatedAt);

/// <summary>Lời mời vào phòng đang chờ người đăng nhập chấp nhận.</summary>
public record TenancyInvitationResponse(
    Guid MemberId, Guid TenancyId, string TenancyName, TenancyRoomSummary? Room, PersonSummary? InvitedBy, DateTime ExpiresAt);

/// <summary>FR-TEN-07: một lượt thuê đang hoạt động trong danh sách của chủ trọ.</summary>
public record LandlordTenancyItem(
    Guid Id, Guid RoomId, string RoomTitle, DateOnly StartDate, long MonthlyRent, int ActiveMembers, short MaxOccupants,
    TenancyMemberResponse? Representative, InvoiceSummary? LatestInvoice);

public record LandlordTenancyGroup(Guid PropertyId, string PropertyName, List<LandlordTenancyItem> Tenancies);

/// <summary>Chat nhóm của lượt thuê (FR-TEN-06): tên phòng và các thành viên có tài khoản đang ở.</summary>
public record HouseholdSummary(Guid TenancyId, string Name, List<PersonSummary> Members);
