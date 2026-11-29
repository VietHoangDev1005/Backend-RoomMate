namespace RoomMate.Domain.DTO.ResponseModel;

/// <summary>
/// Chỉ số một kỳ kèm lượng tiêu thụ so với kỳ trước (dùng cho biểu đồ FR-INV-08). Status: PendingConfirmation | Confirmed.
/// </summary>
public record MeterReadingResponse(
    Guid Id, string Period, bool IsInitial, int ElectricityReading, int? WaterReading, int? ElectricityOldFinal, int? ElectricityNewStart,
    int? WaterOldFinal, int? WaterNewStart, int? ElectricityUsage, int? WaterUsage, string? PhotoUrl, string Status,
    PersonSummary SubmittedBy, DateTime? ConfirmedAt, DateTime CreatedAt);

public record InvoiceItemResponse(
    Guid Id, string Type, string Description, decimal Quantity, long UnitPrice, long Amount, int? PreviousReading, int? CurrentReading);

public record InvoicePaymentResponse(
    Guid Id, string? PayerName, long Amount, string Method, string? ProofImageUrl, string Status, DateTime? ConfirmedAt, DateTime CreatedAt);

/// <summary>Mã VietQR (BR-58): ảnh QR của tài khoản nhận tiền với đúng số còn phải trả và nội dung chuyển khoản.</summary>
public record VietQrResponse(string ImageUrl, string BankBin, string BankName, string AccountNumber, string AccountName, long Amount, string Content);

/// <summary>Hóa đơn một kỳ "YYYY-MM". Remaining = Total - Paid. VietQr null khi không cần chuyển khoản hoặc phòng tự quản.</summary>
public record InvoiceResponse(
    Guid Id, Guid TenancyId, string TenancyName, string Period, string Status, DateTime? SentAt, DateOnly? DueDate, long TotalAmount,
    long PaidAmount, long Remaining, string? Note, List<InvoiceItemResponse> Items, List<InvoicePaymentResponse> Payments,
    VietQrResponse? VietQr, bool CanManage, DateTime CreatedAt);

/// <summary>FR-INV-09: một tháng: tổng tiền các hóa đơn của kỳ đó và tổng tiền đã thu (theo ngày xác nhận).</summary>
public record MonthlyIncome(string Month, long Billed, long Collected);

public record UnpaidInvoice(Guid Id, Guid TenancyId, string TenancyName, string Period, string Status, DateOnly? DueDate, long TotalAmount, long Remaining);

public record LandlordIncomeResponse(int Year, List<MonthlyIncome> Months, long TotalCollected, List<UnpaidInvoice> Unpaid);
