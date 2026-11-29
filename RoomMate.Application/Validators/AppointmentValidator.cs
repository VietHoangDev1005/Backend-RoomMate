using RoomMate.Domain.Exceptions;

namespace RoomMate.Application.Validators;

/// <summary>BR-32, BR-33.</summary>
public static class AppointmentValidator
{
    public static readonly TimeSpan MinLeadTime = TimeSpan.FromHours(2);
    public const int MaxDaysAhead = 14;
    public static readonly TimeOnly EarliestTime = new(7, 0);
    public static readonly TimeOnly LatestTime = new(21, 0);
    public const int MaxNoteLength = 500;
    public const int MaxReasonLength = 500;

    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    /// <summary>
    /// Trả về giờ hẹn UTC (đã bỏ giây) và ghi chú. Giờ gửi lên phải có múi giờ ("Z" hoặc "+07:00") để không hiểu nhầm giờ địa phương.
    /// </summary>
    public static (DateTime ScheduledAt, string? Note) ValidateCreate(DateTime? scheduledAt, string? note, DateTime utcNow)
    {
        var errors = new Dictionary<string, string[]>();
        var at = DateTime.MinValue;
        if (scheduledAt is not { } value) errors["scheduledAt"] = ["Choose a date and time."];
        else if (value.Kind == DateTimeKind.Unspecified) errors["scheduledAt"] = ["Send the time with a time zone, for example 2026-12-01T09:30:00Z or +07:00."];
        else
        {
            var utc = value.ToUniversalTime();
            at = new DateTime(utc.Year, utc.Month, utc.Day, utc.Hour, utc.Minute, 0, DateTimeKind.Utc);
            var local = TimeOnly.FromDateTime(at + VietnamOffset);
            if (at < utcNow + MinLeadTime) errors["scheduledAt"] = ["The viewing must be at least 2 hours from now."];
            else if (at > utcNow.AddDays(MaxDaysAhead)) errors["scheduledAt"] = [$"The viewing must be within the next {MaxDaysAhead} days."];
            else if (local < EarliestTime || local > LatestTime) errors["scheduledAt"] = ["Viewings are between 7:00 and 21:00 (Vietnam time)."];
        }

        var trimmed = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (trimmed is { Length: > MaxNoteLength }) errors["note"] = [$"Note must not exceed {MaxNoteLength} characters."];
        if (errors.Count > 0) throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.") { Errors = errors };
        return (at, trimmed);
    }

    /// <summary>BR-33: từ chối hoặc hủy bắt buộc có lý do.</summary>
    public static string ValidateReason(string? reason)
    {
        var value = (reason ?? "").Trim();
        if (value.Length is 0 or > MaxReasonLength)
            throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.")
            { Errors = new Dictionary<string, string[]> { ["reason"] = [$"A reason between 1 and {MaxReasonLength} characters is required."] } };
        return value;
    }
}
