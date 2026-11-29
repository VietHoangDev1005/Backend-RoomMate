namespace RoomMate.Domain.Settings;

/// <summary>
/// Thanh toán gói đẩy tin bằng chuyển khoản qua SePay (FR-BOOST-02, BR-93, BR-94). Mục "SePay" trong appsettings.
/// Luồng: backend tạo đơn có mã thanh toán riêng → app hiện mã VietQR (tài khoản nhận của hệ thống, số tiền, nội dung chứa mã đơn)
/// → người dùng chuyển khoản → SePay gọi webhook về backend → backend khớp mã đơn và số tiền rồi kích hoạt gói.
/// </summary>
public class SePaySettings
{
    /// <summary>
    /// API key tự đặt khi tạo webhook trên dashboard SePay (kiểu chứng thực "API Key").
    /// SePay gửi kèm header "Authorization: Apikey {WebhookApiKey}"; sai key thì từ chối webhook (BR-93). Bí mật, không commit.
    /// </summary>
    public string WebhookApiKey { get; set; } = "";

    /// <summary>Tên viết tắt ngân hàng của tài khoản nhận tiền theo SePay, ví dụ "MBBank", "Vietcombank" (tham số bank của mã QR).</summary>
    public string BankCode { get; set; } = "";

    /// <summary>Số tài khoản nhận tiền của hệ thống (đã liên kết với SePay).</summary>
    public string AccountNumber { get; set; } = "";

    /// <summary>Tên chủ tài khoản, hiển thị trên màn hình thanh toán để người dùng đối chiếu.</summary>
    public string AccountName { get; set; } = "";

    /// <summary>
    /// Tiền tố mã thanh toán, phải trùng "Cấu trúc mã thanh toán" khai báo trên SePay để SePay nhận ra mã trong nội dung chuyển khoản
    /// (ví dụ "RM" thì mã đơn là RM + chữ số, như RM1234567).
    /// </summary>
    public string OrderCodePrefix { get; set; } = "RM";

    /// <summary>Đơn hết hạn sau 15 phút chưa nhận tiền; tiền về muộn vẫn kích hoạt nếu đúng mã và đủ tiền (BR-93).</summary>
    public int OrderExpiryMinutes { get; set; } = 15;

    /// <summary>Ảnh mã VietQR do SePay tạo: {QrImageBaseUrl}?acc=...&amp;bank=...&amp;amount=...&amp;des=...</summary>
    public string QrImageBaseUrl { get; set; } = "https://qr.sepay.vn/img";

    /// <summary>Đã khai báo đủ để nhận thanh toán thật chưa.</summary>
    public bool IsConfigured =>
        WebhookApiKey.Length >= 16 && BankCode.Length > 0 && AccountNumber.Length > 0 && AccountName.Length > 0 && OrderCodePrefix.Length > 0;
}

/// <summary>Một gói đẩy tin (BR-90: giá và thời hạn nằm trong cấu hình). Mục "BoostPackages" trong appsettings.</summary>
public class BoostPackageOption
{
    public string Code { get; set; } = "";

    public short DurationDays { get; set; }

    /// <summary>VNĐ.</summary>
    public long Price { get; set; }
}
