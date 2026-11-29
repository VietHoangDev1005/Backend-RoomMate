namespace RoomMate.Domain.DTO.RequestModel;

/// <summary>Thành viên thêm lúc tạo lượt thuê: có Email thì gửi lời mời; không có thì là thành viên tạm (BR-51).</summary>
public record TenancyMemberInput(string? FullName, string? Phone, string? Email);

/// <summary>
/// FR-TEN-01: chủ trọ tạo lượt thuê cho phòng của mình. MonthlyRent, Deposit bỏ trống thì lấy từ phòng (BR-52).
/// WaterReading bắt buộc khi dãy trọ tính nước theo m³ (BR-54).
/// </summary>
public record CreateTenancyRequest(
    DateOnly? StartDate, long? MonthlyRent, long? Deposit, short? BillingDay, short? PaymentDueDays,
    int? ElectricityReading, int? WaterReading, List<TenancyMemberInput>? Members);

/// <summary>FR-TEN-02: người thuê tự tạo phòng tự quản khi chủ trọ không dùng app (BR-59).</summary>
public record CreateSelfManagedTenancyRequest(
    string? DisplayName, string? AddressText, DateOnly? StartDate, long? MonthlyRent, long? Deposit, short? BillingDay);

/// <summary>FR-TEN-03: mời bằng email hoặc số điện thoại. MemberId: mời người có tài khoản gộp vào thành viên tạm đó.</summary>
public record InviteTenancyMemberRequest(string? Email, string? Phone, Guid? MemberId);

/// <summary>Thành viên tạm chưa có tài khoản: tên bắt buộc, số điện thoại tùy chọn.</summary>
public record AddTemporaryMemberRequest(string? FullName, string? Phone);

public record JoinTenancyRequest(string? Code);

public record ChangeRepresentativeRequest(Guid? MemberId);

/// <summary>
/// Ngày rời, mặc định hôm nay (giờ Việt Nam). BR-67: còn số dư chia tiền thì chỉ rời được khi người đại diện gửi
/// AllowUnsettledBalance = true.
/// </summary>
public record LeaveTenancyRequest(DateOnly? LeftOn, bool AllowUnsettledBalance = false);

/// <summary>Ngày kết thúc, mặc định hôm nay; không sớm hơn ngày vào (BR-50).</summary>
public record EndTenancyRequest(DateOnly? EndDate);
