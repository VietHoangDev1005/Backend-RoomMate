namespace RoomMate.Domain.DTO.ResponseModel;

/// <summary>
/// NFR-09: chữ ký tải ảnh thẳng lên Cloudinary (signed upload). App gửi multipart/form-data tới UploadUrl gồm
/// file, api_key = ApiKey, timestamp = Timestamp, signature = Signature, folder = Folder, allowed_formats = AllowedFormats,
/// transformation = Transformation (giữ nguyên từng giá trị, thiếu hoặc sửa một trường thì Cloudinary từ chối).
/// Cloudinary trả về secure_url và public_id; app gửi lại các giá trị này cho API tương ứng (hồ sơ, tin nhắn, phòng...).
/// Một chữ ký dùng được cho nhiều ảnh cùng mục đích tới ExpiresAt (Cloudinary nhận chữ ký trong 1 giờ).
/// </summary>
public record UploadSignatureResponse(
    string Purpose,
    string UploadUrl,
    string CloudName,
    string ApiKey,
    long Timestamp,
    string Signature,
    string Folder,
    string AllowedFormats,
    string Transformation,
    int MaxBytes,
    int MaxDimension,
    DateTime ExpiresAt);
