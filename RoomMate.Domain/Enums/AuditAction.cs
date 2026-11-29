namespace RoomMate.Domain.Enums;

/// <summary>Giá trị audit_logs.action / target_type cho thao tác của Admin (BR-81).</summary>
public static class AuditAction
{
    public const string ApproveRoom = nameof(ApproveRoom);
    public const string RejectRoom = nameof(RejectRoom);
    public const string SuspendRoom = nameof(SuspendRoom);
    public const string ReopenRoom = nameof(ReopenRoom);
    public const string CreateAmenity = nameof(CreateAmenity);
    public const string UpdateAmenity = nameof(UpdateAmenity);
    public const string CreateCampus = nameof(CreateCampus);
    public const string UpdateCampus = nameof(UpdateCampus);
    public const string ImportCampuses = nameof(ImportCampuses);
    public const string HideReview = nameof(HideReview);
    public const string ShowReview = nameof(ShowReview);
    public const string LockUser = nameof(LockUser);
    public const string UnlockUser = nameof(UnlockUser);
    public const string CreateStaff = nameof(CreateStaff);
    public const string HideMessage = nameof(HideMessage);
    public const string ResolveReport = nameof(ResolveReport);
}

public static class AuditTarget
{
    public const string Room = nameof(Room);
    public const string Amenity = nameof(Amenity);
    public const string Campus = nameof(Campus);
    public const string Review = nameof(Review);
    public const string User = nameof(User);
    public const string Message = nameof(Message);

    /// <summary>target_id = "{targetType}:{targetId}" của đối tượng bị báo cáo; một lần xử lý đóng mọi báo cáo đang mở của nó.</summary>
    public const string Report = nameof(Report);
}
