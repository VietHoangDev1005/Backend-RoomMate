namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class OtpPurpose
{
    public const string Register = nameof(Register);
    public const string ResetPassword = nameof(ResetPassword);
    public const string ChangeEmail = nameof(ChangeEmail);
}
