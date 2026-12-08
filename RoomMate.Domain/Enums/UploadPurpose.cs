namespace RoomMate.Domain.Enums;

/// <summary>Mục đích tải ảnh (NFR-09): quyết định thư mục trên Cloudinary, kích thước tối đa và ai được tải.</summary>
public static class UploadPurpose
{
    /// <summary>Ảnh đại diện (FR-AUTH-06): mọi tài khoản.</summary>
    public const string Avatar = nameof(Avatar);

    /// <summary>Ảnh phòng (BR-12): chỉ Chủ trọ.</summary>
    public const string Room = nameof(Room);

    /// <summary>Ảnh gửi trong chat (BR-31): Người thuê và Chủ trọ.</summary>
    public const string Chat = nameof(Chat);

    /// <summary>Ảnh đồng hồ điện nước (FR-AI-02, bằng chứng chỉ số): Người thuê và Chủ trọ.</summary>
    public const string Meter = nameof(Meter);

    /// <summary>Ảnh chứng từ chuyển khoản khi báo đã trả hóa đơn: Người thuê.</summary>
    public const string PaymentProof = nameof(PaymentProof);

    public static readonly string[] All = [Avatar, Room, Chat, Meter, PaymentProof];
}
