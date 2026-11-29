using System.Text.Json;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;
using RoomMate.Domain.Entities;
using RoomMate.Domain.Enums;
using RoomMate.Domain.Exceptions;

namespace RoomMate.Application.Services;

/// <summary>FR-NOTI-01 đến FR-NOTI-03, FR-APT-05, BR-15, BR-38.</summary>
public sealed class NotificationService(
    INotificationRepository notifications,
    IUserRepository users,
    ITokenService tokenService,
    IRealtimePublisher realtime,
    IPushQueue pushQueue,
    IPushSender pushSender,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : INotificationService
{
    /// <summary>Tên sự kiện realtime gửi tới client.</summary>
    public const string RealtimeEvent = "notification";

    public const int MaxPageSize = 50;

    /// <summary>BR-38.</summary>
    public static readonly TimeSpan Retention = TimeSpan.FromDays(90);

    /// <summary>FR-APT-05.</summary>
    public static readonly TimeSpan AppointmentReminderWindow = TimeSpan.FromHours(2);

    /// <summary>BR-15: nhắc sau 30 ngày chưa xác nhận còn trống.</summary>
    public static readonly TimeSpan ConfirmReminderAfter = TimeSpan.FromDays(30);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly string[] Platforms = [DevicePlatform.Android, DevicePlatform.Ios, DevicePlatform.Web];

    public async Task NotifyAsync(Guid userId, string type, IReadOnlyDictionary<string, string> args, IReadOnlyDictionary<string, string> data,
        CancellationToken ct)
    {
        var user = await users.GetByIdAsync(userId, ct);
        if (user is null) return;   // tài khoản đã xóa: không còn ai để báo

        // Dữ liệu lưu tiếng Anh; tham số của mẫu nằm trong data để dựng lại theo ngôn ngữ người xem (đổi ngôn ngữ thì thông báo cũ
        // cũng đổi theo). Thông báo đẩy dựng sẵn theo ngôn ngữ người nhận vì điện thoại hiện thẳng, app không xử lý được.
        var (title, body) = NotificationTemplates.Render(type, AppLanguage.En, args);
        var stored = new Dictionary<string, string>(args);
        foreach (var (key, value) in data) stored[key] = value;
        var notification = new Notification
        {
            Id = Guid.CreateVersion7(), UserId = userId, Type = type, Title = title, Body = body,
            Data = JsonSerializer.Serialize(stored, Json), CreatedAt = Now(),
        };
        notifications.Add(notification);
        await unitOfWork.SaveChangesAsync(ct);

        await realtime.SendToUserAsync(userId, RealtimeEvent, ToResponse(notification, user.Language), ct);
        var (pushTitle, pushBody) = NotificationTemplates.Render(type, user.Language, args);
        Enqueue(user, notification.Id, type, pushTitle, pushBody, data);
    }

    public async Task PushOnlyAsync(Guid userId, string type, IReadOnlyDictionary<string, string> args, IReadOnlyDictionary<string, string> data,
        CancellationToken ct)
    {
        var user = await users.GetByIdAsync(userId, ct);
        if (user is null) return;
        var (title, body) = NotificationTemplates.Render(type, user.Language, args);
        Enqueue(user, null, type, title, body, data);
    }

    public async Task<NotificationPageResponse> GetPageAsync(Guid userId, Guid? before, int limit, CancellationToken ct)
    {
        limit = Math.Clamp(limit, 1, MaxPageSize);
        var items = await notifications.GetPageAsync(userId, before, limit, ct);
        var unread = await notifications.CountUnreadAsync(userId, ct);
        var language = (await users.GetByIdAsync(userId, ct))?.Language ?? AppLanguage.En;
        return new NotificationPageResponse(items.Select(n => ToResponse(n, language)).ToList(), unread, items.Count == limit ? items[^1].Id : null);
    }

    public async Task<UnreadCountResponse> GetUnreadCountAsync(Guid userId, CancellationToken ct) =>
        new(await notifications.CountUnreadAsync(userId, ct));

    public async Task MarkReadAsync(Guid userId, Guid notificationId, CancellationToken ct)
    {
        if (!await notifications.MarkReadAsync(userId, notificationId, Now(), ct))
            throw new AppException(404, "NOTIFICATION_NOT_FOUND", "Notification not found.");
    }

    public Task MarkAllReadAsync(Guid userId, CancellationToken ct) => notifications.MarkAllReadAsync(userId, Now(), ct);

    public async Task RegisterPushTokenAsync(Guid userId, PushTokenRequest request, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.RefreshToken)) errors["refreshToken"] = ["Send the refresh token of this device's session."];
        var fcm = request.FcmToken?.Trim() ?? "";
        if (fcm.Length is 0 or > 512) errors["fcmToken"] = ["FCM token is required (at most 512 characters)."];
        var platform = Platforms.FirstOrDefault(p => string.Equals(p, request.Platform?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (platform is null) errors["platform"] = ["Platform must be Android, Ios or Web."];
        if (errors.Count > 0) throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.") { Errors = errors };

        if (!await notifications.SetPushTokenAsync(userId, tokenService.HashRefreshToken(request.RefreshToken!), fcm, platform!, Now(), ct))
            throw new AppException(404, "SESSION_NOT_FOUND", "This session has ended. Sign in again on this device.");
    }

    public Task RemovePushTokenAsync(Guid userId, RemovePushTokenRequest request, CancellationToken ct) =>
        string.IsNullOrWhiteSpace(request.RefreshToken)
            ? throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.")
            { Errors = new Dictionary<string, string[]> { ["refreshToken"] = ["Send the refresh token of this device's session."] } }
            : notifications.RemovePushTokenAsync(userId, tokenService.HashRefreshToken(request.RefreshToken), ct);

    public async Task<NotificationSettingsResponse> GetSettingsAsync(Guid userId, CancellationToken ct)
    {
        var user = await users.GetByIdAsync(userId, ct) ?? throw new AppException(401, "UNAUTHORIZED", "Please sign in again.");
        return new NotificationSettingsResponse(user.MutedPushTypes, [.. NotificationType.All]);
    }

    public async Task<NotificationSettingsResponse> UpdateSettingsAsync(Guid userId, NotificationSettingsRequest request, CancellationToken ct)
    {
        var muted = new List<string>();
        foreach (var type in request.MutedTypes ?? [])
        {
            var match = NotificationType.All.FirstOrDefault(t => string.Equals(t, type?.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.")
                { Errors = new Dictionary<string, string[]> { ["mutedTypes"] = [$"Unknown notification type '{type}'."] } };
            if (!muted.Contains(match)) muted.Add(match);
        }

        var user = await users.GetByIdAsync(userId, ct) ?? throw new AppException(401, "UNAUTHORIZED", "Please sign in again.");
        user.MutedPushTypes = muted;
        user.UpdatedAt = Now();
        await unitOfWork.SaveChangesAsync(ct);
        return new NotificationSettingsResponse(muted, [.. NotificationType.All]);
    }

    public async Task DispatchPushAsync(PushMessage message, CancellationToken ct)
    {
        if (!pushSender.IsConfigured) return;
        var tokens = await notifications.GetPushTokensAsync(message.UserId, Now(), ct);
        if (tokens.Count == 0) return;
        var invalid = await pushSender.SendAsync(tokens, message, ct);
        if (invalid.Count > 0) await notifications.ClearPushTokensAsync(invalid, ct);
    }

    public async Task<(int AppointmentReminders, int ListingReminders, int Deleted)> RunScheduledAsync(CancellationToken ct)
    {
        var now = Now();
        var appointments = await notifications.GetDueAppointmentRemindersAsync(now, AppointmentReminderWindow, ct);
        foreach (var a in appointments)
        {
            var args = new Dictionary<string, string> { ["room"] = a.RoomTitle, ["time"] = a.ScheduledAt.ToString("O") };
            var data = new Dictionary<string, string> { ["appointmentId"] = a.AppointmentId.ToString(), ["roomId"] = a.RoomId.ToString() };
            await NotifyAsync(a.TenantId, NotificationType.AppointmentReminder, args, data, ct);
            await NotifyAsync(a.LandlordId, NotificationType.AppointmentReminder, args, data, ct);
        }

        var listings = await notifications.GetDueListingRemindersAsync(now - ConfirmReminderAfter, ct);
        foreach (var r in listings)
            await NotifyAsync(r.LandlordId, NotificationType.ConfirmAvailableReminder,
                new Dictionary<string, string> { ["room"] = r.RoomTitle },
                new Dictionary<string, string> { ["roomId"] = r.RoomId.ToString() }, ct);

        var deleted = await notifications.DeleteOlderThanAsync(now - Retention, ct);
        return (appointments.Count, listings.Count, deleted);
    }

    // ----- Hỗ trợ -----

    private void Enqueue(User user, Guid? notificationId, string type, string title, string body, IReadOnlyDictionary<string, string> data)
    {
        // FR-NOTI-03: loại đã tắt chỉ bỏ phần đẩy; thông báo trong app vẫn còn.
        if (user.MutedPushTypes.Contains(type)) return;
        var payload = new Dictionary<string, string>(data) { ["type"] = type };
        if (notificationId is { } id) payload["notificationId"] = id.ToString();
        pushQueue.Enqueue(new PushMessage(user.Id, type, title, body, payload));
    }

    private DateTime Now() => timeProvider.GetUtcNow().UtcDateTime;

    /// <summary>Tiêu đề, nội dung theo ngôn ngữ người xem; thiếu tham số (thông báo cũ hoặc mẫu đã đổi) thì dùng bản tiếng Anh đã lưu.</summary>
    private static NotificationResponse ToResponse(Notification n, string language)
    {
        JsonElement? data = n.Data is null ? null : JsonDocument.Parse(n.Data).RootElement.Clone();
        var (title, body) = (n.Title, n.Body);
        if (language != AppLanguage.En && NotificationTemplates.Has(n.Type))
        {
            var args = data is { ValueKind: JsonValueKind.Object } d
                ? d.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.String).ToDictionary(p => p.Name, p => p.Value.GetString()!)
                : [];
            var rendered = NotificationTemplates.Render(n.Type, language, args);
            if (!rendered.Title.Contains('{') && !rendered.Body.Contains('{')) (title, body) = rendered;
        }
        return new NotificationResponse(n.Id, n.Type, title, body, data, n.ReadAt, n.CreatedAt);
    }
}
