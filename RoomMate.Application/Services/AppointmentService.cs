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
/// FR-APT-01 đến FR-APT-04, BR-32, BR-33. Mỗi lần đổi trạng thái đều báo cho bên còn lại (FR-NOTI-02); nhắc trước 2 giờ
/// (FR-APT-05) do NotificationService chạy định kỳ.
/// </summary>
public sealed class AppointmentService(
    IAppointmentRepository appointments,
    IUserRepository users,
    INotificationService notifications,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : IAppointmentService
{
    /// <summary>BR-32.</summary>
    public const int MaxPendingPerTenant = 5;

    /// <summary>FR-APT-04: dạng lịch tuần, tối đa một tháng mỗi lần tải.</summary>
    public const int MaxRangeDays = 31;

    private static readonly string[] Statuses =
    [
        AppointmentStatus.Pending, AppointmentStatus.Confirmed, AppointmentStatus.Rejected,
        AppointmentStatus.Cancelled, AppointmentStatus.Expired, AppointmentStatus.Completed,
    ];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<AppointmentResponse> CreateAsync(Guid tenantId, Guid roomId, CreateAppointmentRequest request, CancellationToken ct)
    {
        await EnsureActiveAsync(tenantId, ct);
        var now = Now();
        var (scheduledAt, note) = AppointmentValidator.ValidateCreate(request.ScheduledAt, request.Note, now);
        var room = await appointments.GetBookableRoomAsync(roomId, ct)
            ?? throw new AppException(404, "ROOM_NOT_FOUND", "Room not found.");

        // BR-32: một lịch đang chờ hoặc đã xác nhận cho mỗi phòng, tối đa 5 lịch chờ cùng lúc. Hai request song song cho cùng
        // phòng bị unique index ux_appointments_one_active_per_room chặn (409 qua ExceptionMiddleware).
        if (await appointments.HasActiveForRoomAsync(tenantId, roomId, ct))
            throw new AppException(409, "APPOINTMENT_EXISTS", "You already have a pending or confirmed viewing for this room.");
        if (await appointments.CountPendingAsync(tenantId, ct) >= MaxPendingPerTenant)
            throw new AppException(409, "TOO_MANY_PENDING_APPOINTMENTS",
                $"You can have at most {MaxPendingPerTenant} pending viewings. Wait for a reply or cancel one first.");

        var appointment = new Appointment
        {
            Id = Guid.CreateVersion7(),
            RoomId = room.Id,
            TenantId = tenantId,
            LandlordId = room.Property.LandlordId,
            ScheduledAt = scheduledAt,
            Note = note,
            Status = AppointmentStatus.Pending,
            CreatedAt = now,
            UpdatedAt = now,
        };
        appointments.Add(appointment);
        await unitOfWork.SaveChangesAsync(ct);
        var created = await FindAsync(appointment.Id, ct);
        await NotifyAsync(created, created.LandlordId, NotificationType.AppointmentRequested, created.Tenant.FullName, null, ct);
        return ToResponse(created);
    }

    public async Task<AppointmentResponse> GetAsync(Guid userId, Guid appointmentId, CancellationToken ct)
    {
        var appointment = await FindAsync(appointmentId, ct);
        if (appointment.TenantId != userId && appointment.LandlordId != userId) throw NotFound();
        return ToResponse(appointment);
    }

    public async Task<List<AppointmentResponse>> GetMineAsTenantAsync(Guid tenantId, string? status, CancellationToken ct) =>
        (await appointments.GetForTenantAsync(tenantId, ParseStatus(status), ct)).Select(ToResponse).ToList();

    public async Task<List<AppointmentResponse>> GetMineAsLandlordAsync(Guid landlordId, string? status, DateTime? from, DateTime? to,
        CancellationToken ct)
    {
        var parsed = ParseStatus(status);
        DateTime? fromUtc = from?.ToUniversalTime(), toUtc = to?.ToUniversalTime();
        if (fromUtc is not null && toUtc is not null && (toUtc <= fromUtc || toUtc - fromUtc > TimeSpan.FromDays(MaxRangeDays)))
            throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.")
            { Errors = new Dictionary<string, string[]> { ["to"] = [$"'to' must be after 'from' and at most {MaxRangeDays} days later."] } };
        return (await appointments.GetForLandlordAsync(landlordId, parsed, fromUtc, toUtc, ct)).Select(ToResponse).ToList();
    }

    public async Task<AppointmentResponse> ConfirmAsync(Guid landlordId, Guid appointmentId, CancellationToken ct)
    {
        var appointment = await FindForLandlordAsync(landlordId, appointmentId, ct);
        var now = Now();
        EnsureStatus(appointment, AppointmentStatus.Pending);
        // BR-33: lịch chờ đã qua giờ hẹn thì coi như Hết hạn, không xác nhận được nữa (job có thể chưa kịp chạy).
        if (appointment.ScheduledAt <= now)
        {
            appointment.Status = AppointmentStatus.Expired;
            appointment.UpdatedAt = now;
            await unitOfWork.SaveChangesAsync(ct);
            throw new AppException(409, "APPOINTMENT_EXPIRED", "This viewing time has already passed.");
        }

        appointment.Status = AppointmentStatus.Confirmed;
        appointment.ConfirmedAt = now;
        appointment.UpdatedAt = now;
        await unitOfWork.SaveChangesAsync(ct);
        await NotifyAsync(appointment, appointment.TenantId, NotificationType.AppointmentConfirmed, appointment.Landlord.FullName, null, ct);
        return ToResponse(appointment);
    }

    public async Task<AppointmentResponse> RejectAsync(Guid landlordId, Guid appointmentId, AppointmentReasonRequest request, CancellationToken ct)
    {
        var reason = AppointmentValidator.ValidateReason(request.Reason);
        var appointment = await FindForLandlordAsync(landlordId, appointmentId, ct);
        EnsureStatus(appointment, AppointmentStatus.Pending);

        appointment.Status = AppointmentStatus.Rejected;
        appointment.RejectReason = reason;
        appointment.UpdatedAt = Now();
        await unitOfWork.SaveChangesAsync(ct);
        await NotifyAsync(appointment, appointment.TenantId, NotificationType.AppointmentRejected, appointment.Landlord.FullName, reason, ct);
        return ToResponse(appointment);
    }

    public async Task<AppointmentResponse> CancelAsync(Guid userId, Guid appointmentId, AppointmentReasonRequest request, CancellationToken ct)
    {
        var reason = AppointmentValidator.ValidateReason(request.Reason);
        var appointment = await FindAsync(appointmentId, ct);
        if (appointment.TenantId != userId && appointment.LandlordId != userId) throw NotFound();
        EnsureStatus(appointment, AppointmentStatus.Pending, AppointmentStatus.Confirmed);
        var now = Now();
        if (appointment.ScheduledAt <= now)
            throw new AppException(409, "APPOINTMENT_STARTED", "A viewing can only be cancelled before its time.");

        appointment.Status = AppointmentStatus.Cancelled;
        appointment.CancelReason = reason;
        appointment.CancelledById = userId;
        appointment.UpdatedAt = now;
        await unitOfWork.SaveChangesAsync(ct);
        var byTenant = userId == appointment.TenantId;
        await NotifyAsync(appointment, byTenant ? appointment.LandlordId : appointment.TenantId, NotificationType.AppointmentCancelled,
            byTenant ? appointment.Tenant.FullName : appointment.Landlord.FullName, reason, ct);
        return ToResponse(appointment);
    }

    public async Task<(int Expired, int Completed)> UpdateStatusesAsync(CancellationToken ct)
    {
        var now = Now();
        var expired = await appointments.GetPendingPastAsync(now, ct);
        var completed = await appointments.GetConfirmedFinishedAsync(now, ct);
        foreach (var a in expired) { a.Status = AppointmentStatus.Expired; a.UpdatedAt = now; }
        foreach (var a in completed) { a.Status = AppointmentStatus.Completed; a.UpdatedAt = now; }
        await unitOfWork.SaveChangesAsync(ct);

        // Hết hạn: báo người thuê. Đã diễn ra: mời người thuê đánh giá phòng (BR-34).
        foreach (var a in expired) await NotifyAsync(a, a.TenantId, NotificationType.AppointmentExpired, a.Landlord.FullName, null, ct);
        foreach (var a in completed) await NotifyAsync(a, a.TenantId, NotificationType.AppointmentCompleted, a.Landlord.FullName, null, ct);
        return (expired.Count, completed.Count);
    }

    // ----- Hỗ trợ -----

    private Task NotifyAsync(Appointment a, Guid recipientId, string type, string actorName, string? reason, CancellationToken ct)
    {
        var args = new Dictionary<string, string> { ["room"] = a.Room.Title, ["name"] = actorName, ["time"] = a.ScheduledAt.ToString("O") };
        if (reason is not null) args["reason"] = reason;
        return notifications.NotifyAsync(recipientId, type, args,
            new Dictionary<string, string> { ["appointmentId"] = a.Id.ToString(), ["roomId"] = a.RoomId.ToString() }, ct);
    }

    private async Task EnsureActiveAsync(Guid userId, CancellationToken ct)
    {
        var user = await users.GetByIdAsync(userId, ct) ?? throw new AppException(401, "UNAUTHORIZED", "Please sign in again.");
        if (user.Status == UserStatus.Locked)
            throw new AppException(403, "ACCOUNT_LOCKED", $"Your account has been locked. Reason: {user.LockReason}");
    }

    private async Task<Appointment> FindAsync(Guid id, CancellationToken ct) => await appointments.GetAsync(id, ct) ?? throw NotFound();

    private async Task<Appointment> FindForLandlordAsync(Guid landlordId, Guid id, CancellationToken ct)
    {
        var appointment = await FindAsync(id, ct);
        return appointment.LandlordId == landlordId ? appointment : throw NotFound();
    }

    private static void EnsureStatus(Appointment appointment, params string[] allowed)
    {
        if (!allowed.Contains(appointment.Status))
            throw new AppException(409, "APPOINTMENT_STATUS_INVALID", $"This viewing is {appointment.Status} and cannot be changed this way.");
    }

    private static string? ParseStatus(string? status)
    {
        if (string.IsNullOrWhiteSpace(status)) return null;
        return Statuses.FirstOrDefault(s => string.Equals(s, status.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.")
            { Errors = new Dictionary<string, string[]> { ["status"] = [$"Status must be one of: {string.Join(", ", Statuses)}."] } };
    }

    private static AppException NotFound() => new(404, "APPOINTMENT_NOT_FOUND", "Viewing appointment not found.");

    private DateTime Now() => timeProvider.GetUtcNow().UtcDateTime;

    private static AppointmentResponse ToResponse(Appointment a)
    {
        var room = a.Room;
        var cover = (JsonSerializer.Deserialize<List<ValidRoomImage>>(room.Images, Json) ?? []).FirstOrDefault()?.Url;
        return new AppointmentResponse(
            a.Id, a.RoomId, room.Title, cover, room.Property.Name, room.Property.AddressLine, room.Property.Ward.Name,
            room.Property.Ward.ProvinceName,
            new PersonSummary(a.Tenant.Id, a.Tenant.FullName, a.Tenant.AvatarUrl),
            new PersonSummary(a.Landlord.Id, a.Landlord.FullName, a.Landlord.AvatarUrl),
            a.ScheduledAt, a.Note, a.Status, a.ConfirmedAt, a.RejectReason, a.CancelReason, a.CancelledById, a.CreatedAt, a.UpdatedAt);
    }
}
