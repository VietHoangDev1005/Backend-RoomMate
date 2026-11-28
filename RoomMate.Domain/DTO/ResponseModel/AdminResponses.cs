namespace RoomMate.Domain.DTO.ResponseModel;

public record PagedResponse<T>(List<T> Items, int Page, int PageSize, int TotalCount);

public record LandlordSummary(Guid Id, string FullName, string? Phone, string Email);

/// <summary>FR-ADM-04: một trường đã đổi so với bản đã duyệt gần nhất (giá trị dạng JSON).</summary>
public record FieldChange(string Field, string? Approved, string? Current);

/// <summary>FR-ADM-03: tin trong hàng chờ duyệt, xem giống giao diện người dùng kèm thông tin dãy trọ và chủ trọ.</summary>
public record ReviewRoomResponse(RoomResponse Room, PropertyResponse Property, LandlordSummary Landlord, List<FieldChange> Changes);

public record AdminAmenityResponse(int Id, string Code, string NameVi, string NameEn, string? Icon, short SortOrder, bool IsHidden);

public record CampusResponse(
    Guid Id, string SchoolName, string? SchoolShortName, string? SchoolNameEn, string? SchoolLogoUrl,
    string Name, string Address, int WardId, string WardName, string ProvinceName,
    double Latitude, double Longitude, bool IsHidden);

public record CampusImportResult(int Created, int Updated);

// ---------- Dashboard (FR-ADM-02, NFR-12) ----------

/// <summary>Số lượt gọi dịch vụ ngoài trong ngày (giờ Việt Nam) so với hạn mức miễn phí; Warning = đã dùng từ 80% trở lên.</summary>
public record QuotaUsage(string Provider, int Used, int Limit, int Percent, bool Warning);

public record DashboardResponse(
    Dictionary<string, int> UsersByRole,
    int NewUsersLast7Days,
    int NewUsersLast30Days,
    Dictionary<string, int> RoomsByApproval,
    Dictionary<string, int> RoomsByStatus,
    int PendingRooms,
    int OpenReports,
    int OpenReportTargets,
    List<QuotaUsage> Quotas);

// ---------- Người dùng (FR-ADM-06) ----------

public record AdminUserResponse(
    Guid Id, string Role, string Email, string? Phone, string FullName, string? AvatarUrl, string Status, string? LockReason,
    DateTime? LockedAt, bool IsVerified, DateTime? LastLoginAt, DateTime CreatedAt);

public record AdminUserRoom(Guid Id, string Title, string ApprovalStatus, string Status, DateTime UpdatedAt);

/// <summary>Hồ sơ kèm tin đăng (chủ trọ) và số báo cáo đang mở nhắm vào người này.</summary>
public record AdminUserDetailResponse(AdminUserResponse User, List<AdminUserRoom> Rooms, int OpenReportsAgainst);

// ---------- Báo cáo vi phạm (FR-ADM-05) ----------

/// <summary>Đối tượng bị báo cáo: tóm tắt nội dung và người đăng (Owner) để chọn hành động.</summary>
public record ReportTargetSummary(string Type, string Id, string? Title, string? Content, bool IsHidden, LandlordSummary? Owner);

/// <summary>Một dòng trong danh sách: gộp các báo cáo cùng đối tượng, nhiều lượt báo cáo lên đầu.</summary>
public record ReportGroupResponse(
    ReportTargetSummary Target, int OpenCount, Dictionary<string, int> Reasons, DateTime FirstReportedAt, DateTime LastReportedAt);

public record ReportItemResponse(
    Guid Id, PersonSummary Reporter, string Reason, string? Description, string Status, string? Action, string? HandlerNote,
    PersonSummary? HandledBy, DateTime? HandledAt, DateTime CreatedAt);

public record ReportDetailResponse(ReportTargetSummary Target, List<ReportItemResponse> Reports);

public record ResolveReportResult(int Resolved, string Status, string Action);

// ---------- Nhật ký (FR-ADM-08) và job nền (FR-ADM-09) ----------

public record AuditLogResponse(
    Guid Id, PersonSummary Actor, string ActorRole, string Action, string TargetType, string TargetId, string? Reason, DateTime CreatedAt);

public record JobStatusResponse(
    string Name, DateTime? LastStartedAt, DateTime? LastFinishedAt, bool? LastSucceeded, string? LastResult, string? LastError,
    DateTime? LastSucceededAt, int Runs, int Failures);
