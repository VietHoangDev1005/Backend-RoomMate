namespace RoomMate.Domain.DTO.RequestModel;

/// <summary>NFR-09: xin chữ ký để app tải ảnh thẳng lên Cloudinary. Purpose: Avatar, Room, Chat, Meter, PaymentProof.</summary>
public record UploadSignatureRequest(string? Purpose);
