namespace RoomMate.Domain.Settings;

/// <summary>Giới hạn OTP qua email (BR-03, BR-04), đọc từ mục "Otp" trong appsettings. OTP lưu trên Redis.</summary>
public class OtpSettings
{
    /// <summary>Tiền tố khóa Redis, để nhiều môi trường (dev, test) dùng chung một Redis mà không đụng nhau.</summary>
    public string RedisKeyPrefix { get; set; } = "roommate:";

    /// <summary>Mã hết hạn sau 60 giây; quá hạn thì nhập đúng cũng không được.</summary>
    public int ValiditySeconds { get; set; } = 60;

    /// <summary>Gửi lại cách lần trước tối thiểu 60 giây.</summary>
    public int ResendCooldownSeconds { get; set; } = 60;

    /// <summary>Mỗi email gửi tối đa 5 lần trong cửa sổ; lần thứ 6 thì khóa email.</summary>
    public int MaxSendsPerEmail { get; set; } = 5;

    /// <summary>Mỗi địa chỉ IP gửi tối đa 5 lần trong cửa sổ.</summary>
    public int MaxSendsPerIp { get; set; } = 5;

    /// <summary>Cửa sổ đếm số lần gửi, tính bằng giờ.</summary>
    public int SendWindowHours { get; set; } = 24;

    /// <summary>Nhập sai một mã 5 lần thì mã hết hiệu lực.</summary>
    public int MaxFailedAttempts { get; set; } = 5;

    /// <summary>Thời gian khóa email sau khi gửi đủ 5 lần mà chưa xác minh.</summary>
    public int LockHours { get; set; } = 24;

    /// <summary>BR-09: tài khoản chưa xác minh quá 12 giờ bị job nền xóa hẳn.</summary>
    public int UnverifiedAccountLifetimeHours { get; set; } = 12;

    /// <summary>Tài khoản đã xóa: email và số điện thoại đăng ký lại được sau 24 giờ (BR-08).</summary>
    public int DeletedAccountReuseHours { get; set; } = 24;
}
