using System.Text.Json;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Application.Validators;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;
using RoomMate.Domain.Entities;
using RoomMate.Domain.Enums;
using RoomMate.Domain.Exceptions;

namespace RoomMate.Application.Services;

/// <summary>
/// FR-ADM-03, FR-ADM-04, BR-11, BR-18, BR-80, BR-81. Admin chỉ đổi trạng thái duyệt, không sửa nội dung tin.
/// Mỗi thao tác ghi audit_logs cùng lần lưu với thay đổi.
/// </summary>
public sealed class AdminReviewService(
    IListingRepository listings,
    IAuditLogRepository audit,
    INotificationService notifications,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : IAdminReviewService
{
    public const int PageSize = 20;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Bản đã duyệt lưu ở rooms.approved_snapshot: đúng các trường mà sửa thì tin phải duyệt lại (BR-11).
    /// Images giữ dạng JSON của cột rooms.images.
    /// </summary>
    private sealed record Snapshot(
        string Title, string Description, long MonthlyRent, long Deposit, JsonElement Images,
        string AddressLine, int WardId, string WardName, double Latitude, double Longitude);

    public async Task<PagedResponse<ReviewRoomResponse>> GetPendingAsync(int page, CancellationToken ct)
    {
        page = Math.Max(1, page);
        var (rooms, total) = await listings.GetPendingRoomsAsync(page, PageSize, ct);
        return new PagedResponse<ReviewRoomResponse>(rooms.Select(ToResponse).ToList(), page, PageSize, total);
    }

    public async Task<ReviewRoomResponse> GetRoomAsync(Guid roomId, CancellationToken ct) => ToResponse(await FindAsync(roomId, ct));

    public async Task<ReviewRoomResponse> ApproveAsync(Guid adminId, Guid roomId, ApproveRoomRequest request, CancellationToken ct)
    {
        if (request.UpdatedAt is null)
            throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.")
            { Errors = new Dictionary<string, string[]> { ["updatedAt"] = ["Send the updatedAt value of the version you reviewed."] } };

        var room = await FindAsync(roomId, ct);
        EnsurePendingVersion(room, request.UpdatedAt.Value);

        var now = Now();
        room.ApprovalStatus = ApprovalStatus.Approved;
        room.RejectionReasons = [];
        room.RejectionNote = null;
        room.ReviewedAt = now;
        room.ReviewedById = adminId;
        room.ApprovedSnapshot = JsonSerializer.Serialize(TakeSnapshot(room), Json);
        // BR-15: duyệt xong tính là vừa xác nhận còn trống, để tin không bị tự ẩn ngay nếu chờ duyệt lâu.
        room.LastConfirmedAt = now;
        Log(adminId, AuditAction.ApproveRoom, room.Id, null);
        await unitOfWork.SaveChangesAsync(ct);
        await NotifyLandlordAsync(room, NotificationType.ListingApproved, null, ct);
        return ToResponse(room);
    }

    public async Task<ReviewRoomResponse> RejectAsync(Guid adminId, Guid roomId, RejectRoomRequest request, CancellationToken ct)
    {
        var (reasons, note) = AdminValidator.ValidateRejection(request);
        var room = await FindAsync(roomId, ct);
        EnsurePendingVersion(room, request.UpdatedAt!.Value);

        room.ApprovalStatus = ApprovalStatus.Rejected;
        room.RejectionReasons = reasons;
        room.RejectionNote = note;
        room.ReviewedAt = Now();
        room.ReviewedById = adminId;
        var rejection = string.Join(", ", reasons) + (note is null ? "" : $": {note}");
        Log(adminId, AuditAction.RejectRoom, room.Id, rejection);
        await unitOfWork.SaveChangesAsync(ct);
        // "reasons" (mã, cách nhau dấu phẩy) và "note" riêng để web/app hiện lý do bằng ngôn ngữ của chủ trọ.
        await NotifyLandlordAsync(room, NotificationType.ListingRejected, rejection, ct,
            new Dictionary<string, string> { ["reasons"] = string.Join(",", reasons), ["note"] = note ?? "" });
        return ToResponse(room);
    }

    public async Task<ReviewRoomResponse> SuspendAsync(Guid adminId, Guid roomId, SuspendRoomRequest request, CancellationToken ct)
    {
        var reason = AdminValidator.ValidateReason(request.Reason);
        var room = await FindAsync(roomId, ct);
        if (room.ApprovalStatus != ApprovalStatus.Approved)
            throw new AppException(409, "ROOM_NOT_APPROVED", "Only approved listings can be suspended.");

        room.ApprovalStatus = ApprovalStatus.Suspended;
        room.ReviewedAt = Now();
        room.ReviewedById = adminId;
        Log(adminId, AuditAction.SuspendRoom, room.Id, reason);
        await unitOfWork.SaveChangesAsync(ct);
        await NotifyLandlordAsync(room, NotificationType.ListingSuspended, reason, ct);
        return ToResponse(room);
    }

    public async Task<ReviewRoomResponse> ReopenAsync(Guid adminId, Guid roomId, CancellationToken ct)
    {
        var room = await FindAsync(roomId, ct);
        if (room.ApprovalStatus != ApprovalStatus.Suspended)
            throw new AppException(409, "ROOM_NOT_SUSPENDED", "Only suspended listings can be reopened.");

        // Tin bị sửa trường quan trọng trong lúc tạm ẩn thì phải duyệt lại, không mở thẳng (BR-11).
        var changed = Changes(room).Count > 0;
        room.ApprovalStatus = changed ? ApprovalStatus.PendingReview : ApprovalStatus.Approved;
        if (changed) room.SubmittedAt = Now();
        room.ReviewedAt = Now();
        room.ReviewedById = adminId;
        Log(adminId, AuditAction.ReopenRoom, room.Id, changed ? "Content changed while suspended: sent back to review." : null);
        await unitOfWork.SaveChangesAsync(ct);
        // Về Chờ duyệt thì chưa báo; chủ trọ nhận kết quả khi tin được duyệt hoặc từ chối.
        if (!changed) await NotifyLandlordAsync(room, NotificationType.ListingReopened, null, ct);
        return ToResponse(room);
    }

    // ----- Hỗ trợ -----

    private Task NotifyLandlordAsync(Room room, string type, string? reason, CancellationToken ct, Dictionary<string, string>? extra = null)
    {
        var args = new Dictionary<string, string>(extra ?? []) { ["room"] = room.Title };
        if (reason is not null) args["reason"] = reason;
        return notifications.NotifyAsync(room.Property.LandlordId, type, args, new Dictionary<string, string> { ["roomId"] = room.Id.ToString() }, ct);
    }

    private async Task<Room> FindAsync(Guid roomId, CancellationToken ct) =>
        await listings.GetRoomForReviewAsync(roomId, ct) ?? throw new AppException(404, "ROOM_NOT_FOUND", "Room not found.");

    /// <summary>
    /// Chỉ duyệt/từ chối tin đang Chờ duyệt và đúng phiên bản Admin đã xem: updated_at do trigger của database gán lại ở mỗi lần
    /// sửa phòng, nên chủ trọ sửa trong lúc Admin đang xem thì giá trị khác đi.
    /// </summary>
    private static void EnsurePendingVersion(Room room, DateTime updatedAt)
    {
        if (room.ApprovalStatus != ApprovalStatus.PendingReview)
            throw new AppException(409, "ROOM_NOT_PENDING", "This listing is no longer waiting for review.");
        if (room.UpdatedAt != updatedAt.ToUniversalTime())
            throw new AppException(409, "ROOM_CHANGED", "The landlord changed this listing after you opened it. Reload and review it again.");
    }

    private static Snapshot TakeSnapshot(Room r) => new(
        r.Title, r.Description, r.MonthlyRent, r.Deposit, JsonDocument.Parse(r.Images).RootElement.Clone(),
        r.Property.AddressLine, r.Property.WardId, r.Property.Ward.Name, r.Property.Location.Y, r.Property.Location.X);

    /// <summary>FR-ADM-04: các trường khác với bản đã duyệt gần nhất; rỗng nếu tin chưa từng được duyệt.</summary>
    private static List<FieldChange> Changes(Room room)
    {
        if (room.ApprovedSnapshot is null) return [];
        var approved = JsonSerializer.SerializeToElement(JsonSerializer.Deserialize<Snapshot>(room.ApprovedSnapshot, Json), Json);
        var current = JsonSerializer.SerializeToElement(TakeSnapshot(room), Json);

        var changes = new List<FieldChange>();
        foreach (var field in current.EnumerateObject())
        {
            // WardName chỉ để hiển thị; đổi xã đã thể hiện qua WardId.
            if (field.Name == "wardName") continue;
            var before = approved.TryGetProperty(field.Name, out var b) ? b.GetRawText() : null;
            var after = field.Value.GetRawText();
            if (before != after) changes.Add(new FieldChange(field.Name, before, after));
        }

        return changes;
    }

    private void Log(Guid adminId, string action, Guid roomId, string? reason) =>
        audit.Add(new AuditLog
        {
            ActorId = adminId, Action = action, TargetType = AuditTarget.Room, TargetId = roomId.ToString(),
            Reason = reason, CreatedAt = Now(),
        });

    private DateTime Now() => timeProvider.GetUtcNow().UtcDateTime;

    private static ReviewRoomResponse ToResponse(Room r) => new(
        ListingService.ToResponse(r),
        ListingService.ToResponse(r.Property, 0),
        new LandlordSummary(r.Property.Landlord.Id, r.Property.Landlord.FullName, r.Property.Landlord.Phone, r.Property.Landlord.Email),
        Changes(r));
}
