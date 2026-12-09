namespace RoomMate.Domain.Settings;

/// <summary>
/// Cloudinary lưu ảnh phòng, ảnh đại diện, ảnh chat (NFR-09). Mục "Cloudinary" trong appsettings; CloudName, ApiKey, ApiSecret lấy ở
/// Cloudinary Console → Settings → API Keys. ApiSecret là bí mật: chỉ để trong appsettings.Development.json hoặc biến môi trường
/// (Cloudinary__ApiSecret), không commit và không gửi cho client.
/// </summary>
public class CloudinarySettings
{
    public string CloudName { get; set; } = "";

    public string ApiKey { get; set; } = "";

    public string ApiSecret { get; set; } = "";

    /// <summary>Thư mục gốc trên Cloudinary; mỗi loại ảnh một thư mục con theo người tải: {UploadFolder}/rooms, /avatars, /chat, /meters, /payments (UploadService).</summary>
    public string UploadFolder { get; set; } = "roommate";

    /// <summary>BR-12: mỗi ảnh tối đa 5 MB.</summary>
    public int MaxImageBytes { get; set; } = 5 * 1024 * 1024;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(CloudName) && !string.IsNullOrWhiteSpace(ApiKey) && !string.IsNullOrWhiteSpace(ApiSecret);
}
