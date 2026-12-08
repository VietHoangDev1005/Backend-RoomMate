using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;

namespace RoomMate.Application.ServiceInterfaces;

/// <summary>NFR-09: cấp chữ ký tải ảnh lên Cloudinary; ảnh không đi qua API.</summary>
public interface IUploadService
{
    /// <summary>
    /// Chữ ký cho một mục đích tải ảnh. 400 VALIDATION_FAILED nếu mục đích không hợp lệ, 403 FORBIDDEN nếu vai trò không được tải
    /// loại ảnh đó, 503 UPLOAD_UNAVAILABLE nếu máy chủ chưa cấu hình Cloudinary.
    /// </summary>
    UploadSignatureResponse CreateSignature(Guid userId, string role, UploadSignatureRequest request);
}
