using System.Text.RegularExpressions;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.Enums;
using RoomMate.Domain.Exceptions;

namespace RoomMate.Application.Validators;

/// <summary>BR-31, FR-CHAT-04.</summary>
public static partial class ChatValidator
{
    public const int MaxContent = 2000;
    public const int MaxImages = 5;

    /// <summary>FR-RPT-01, FR-RM-07 (RoommateProfile: target_id là user_id của chủ hồ sơ).</summary>
    public static readonly string[] ReportTargets =
    [
        ReportTargetType.Room, ReportTargetType.User, ReportTargetType.Review, ReportTargetType.Message, ReportTargetType.Conversation,
        ReportTargetType.RoommateProfile,
    ];

    public static readonly string[] ReportReasons =
        [ReportReason.FakeOrScam, ReportReason.WrongInformation, ReportReason.AlreadyRented, ReportReason.Inappropriate, ReportReason.Other];

    public static (string? Content, List<string> ImageUrls) ValidateMessage(SendMessageRequest r)
    {
        var errors = new Dictionary<string, string[]>();
        var content = string.IsNullOrWhiteSpace(r.Content) ? null : r.Content.Trim();
        if (content is { Length: > MaxContent }) errors["content"] = [$"A message can have at most {MaxContent} characters."];

        var images = (r.ImageUrls ?? []).Select(u => u?.Trim() ?? "").ToList();
        if (images.Count > MaxImages) errors["imageUrls"] = [$"A message can have at most {MaxImages} photos."];
        else if (images.Any(u => u.Length > 500 || !Uri.TryCreate(u, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
                     || !ImageRegex().IsMatch(uri.AbsolutePath)))
            errors["imageUrls"] = ["Each photo must be an https URL to a JPG, PNG or WEBP file."];

        if (content is null && images.Count == 0) errors["content"] = ["Write a message or attach a photo."];
        if (errors.Count > 0) throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.") { Errors = errors };
        return (content, images);
    }

    public static (string TargetType, string TargetId, string Reason, string? Description) ValidateReport(CreateReportRequest r)
    {
        var errors = new Dictionary<string, string[]>();
        var type = ReportTargets.FirstOrDefault(t => string.Equals(t, r.TargetType?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (type is null) errors["targetType"] = [$"Target type must be one of: {string.Join(", ", ReportTargets)}."];
        var id = r.TargetId?.Trim() ?? "";
        if (id.Length is 0 or > 64) errors["targetId"] = ["Target id is required."];
        var reason = ReportReasons.FirstOrDefault(x => string.Equals(x, r.Reason?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (reason is null) errors["reason"] = [$"Reason must be one of: {string.Join(", ", ReportReasons)}."];
        var description = string.IsNullOrWhiteSpace(r.Description) ? null : r.Description.Trim();
        if (description is { Length: > 1000 }) errors["description"] = ["Description must not exceed 1,000 characters."];
        if (errors.Count > 0) throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.") { Errors = errors };
        return (type!, id, reason!, description);
    }

    [GeneratedRegex(@"\.(?:jpe?g|png|webp)$", RegexOptions.IgnoreCase)]
    private static partial Regex ImageRegex();
}
