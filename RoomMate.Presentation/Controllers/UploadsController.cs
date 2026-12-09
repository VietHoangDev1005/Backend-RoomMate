using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.DTO.RequestModel;
using RoomMate.Domain.DTO.ResponseModel;

namespace RoomMate.Presentation.Controllers;

/// <summary>Tải ảnh (NFR-09): app xin chữ ký ở đây rồi tải ảnh thẳng lên Cloudinary.</summary>
[ApiController]
[Authorize]
[Route("api/uploads")]
public sealed class UploadsController(IUploadService uploadService) : ControllerBase
{
    /// <summary>
    /// Chữ ký tải ảnh: { purpose: Avatar | Room | Chat | Meter | PaymentProof }. Room chỉ Chủ trọ; Chat, Meter cho Người thuê và Chủ trọ;
    /// PaymentProof chỉ Người thuê. 503 UPLOAD_UNAVAILABLE nếu máy chủ chưa cấu hình Cloudinary.
    /// </summary>
    [HttpPost("signature")]
    [ProducesResponseType<UploadSignatureResponse>(StatusCodes.Status200OK)]
    public IActionResult CreateSignature(UploadSignatureRequest request) =>
        Ok(uploadService.CreateSignature(Guid.Parse(User.FindFirst("sub")!.Value), User.FindFirst(ClaimTypes.Role)!.Value, request));
}
