namespace RoomMate.Domain.DTO.RequestModel;

/// <summary>Thay đồng hồ trong kỳ (BR-54): chỉ số cuối của đồng hồ cũ và chỉ số khởi điểm của đồng hồ mới.</summary>
public record MeterReplacement(int? OldFinal, int? NewStart);

/// <summary>
/// FR-INV-01: chỉ số kỳ "YYYY-MM". Chủ trọ nhập là đã xác nhận; người đại diện gửi kèm ảnh, chờ chủ trọ xác nhận.
/// ConfirmHighUsage = true khi người dùng đã xác nhận lượng tiêu thụ cao bất thường (BR-54).
/// </summary>
public record SubmitMeterReadingRequest(
    string? Period, int? ElectricityReading, int? WaterReading, MeterReplacement? ElectricityReplaced, MeterReplacement? WaterReplaced,
    string? PhotoUrl, bool ConfirmHighUsage = false);

/// <summary>FR-INV-02: lập hóa đơn nháp cho kỳ "YYYY-MM".</summary>
public record CreateInvoiceRequest(string? Period);

/// <summary>Dòng nhập tay: Other (phát sinh), Discount (giảm trừ, số âm). Phòng tự quản nhập tay được cả điện, nước, phí (BR-59).</summary>
public record InvoiceItemInput(string? Type, string? Description, long? Amount);

/// <summary>FR-INV-03: sửa hóa đơn nháp; Items thay toàn bộ dòng nhập tay.</summary>
public record UpdateInvoiceRequest(long? RentAmount, string? Note, List<InvoiceItemInput>? Items);

/// <summary>FR-INV-04: "Tôi đã chuyển khoản"; Amount bỏ trống là số còn phải trả.</summary>
public record ReportPaymentRequest(long? Amount, string? ProofImageUrl);

/// <summary>FR-INV-05: xác nhận số tiền thực nhận (bỏ trống là đúng số người thuê báo), hoặc ghi nhận tiền mặt.</summary>
public record ConfirmPaymentRequest(long? Amount);
