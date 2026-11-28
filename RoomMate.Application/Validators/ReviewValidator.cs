using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.Exceptions;

namespace RoomMate.Application.Validators;

/// <summary>BR-34, BR-35.</summary>
public static class ReviewValidator
{
    public const int MinComment = 10;
    public const int MaxComment = 1000;
    public const int MaxReply = 1000;

    public static (short Rating, string Comment) Validate(ReviewRequest r)
    {
        var errors = new Dictionary<string, string[]>();
        if (r.Rating is not (>= 1 and <= 5)) errors["rating"] = ["Rating must be between 1 and 5 stars."];
        var comment = (r.Comment ?? "").Trim();
        if (comment.Length is < MinComment or > MaxComment) errors["comment"] = [$"Comment must be between {MinComment} and {MaxComment} characters."];
        Throw(errors);
        return (r.Rating!.Value, comment);
    }

    public static string ValidateText(string? value, string field, int max)
    {
        var text = (value ?? "").Trim();
        if (text.Length is 0 || text.Length > max) Throw(new() { [field] = [$"Enter between 1 and {max} characters."] });
        return text;
    }

    private static void Throw(Dictionary<string, string[]> errors)
    {
        if (errors.Count > 0) throw new AppException(400, "VALIDATION_FAILED", "One or more fields are invalid.") { Errors = errors };
    }
}
