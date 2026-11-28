namespace RoomMate.Domain.Settings;

/// <summary>
/// Máy chủ SMTP gửi email OTP, đọc từ mục "SmtpSettings" trong appsettings.
/// Để trống Password ở môi trường phát triển thì email được ghi ra log thay vì gửi thật.
/// </summary>
public class SmtpSettings
{
    public string Server { get; set; } = "";

    /// <summary>587 dùng STARTTLS, 465 dùng SSL ngay khi kết nối.</summary>
    public int Port { get; set; } = 587;

    public string SenderName { get; set; } = "RoomMate";

    public string SenderEmail { get; set; } = "";

    public string Username { get; set; } = "";

    /// <summary>Với Gmail là App password 16 ký tự (có thể viết kèm dấu cách), không phải mật khẩu đăng nhập.</summary>
    public string Password { get; set; } = "";

    public bool EnableSsl { get; set; } = true;

    /// <summary>NFR-04: lỗi SMTP không được treo API.</summary>
    public int TimeoutSeconds { get; set; } = 10;
}
