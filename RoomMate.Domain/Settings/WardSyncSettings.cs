namespace RoomMate.Domain.Settings;

/// <summary>
/// Đồng bộ danh mục tỉnh/thành, xã/phường (mục "WardSync" trong appsettings).
/// Nguồn chính: bộ dữ liệu ThangLeQuoc/vietnamese-provinces-database (MIT, cập nhật theo từng nghị quyết).
/// Nguồn phụ: provinces.open-api.vn, dùng để tra xã cũ sang xã mới khi sáp nhập và để đối chiếu chéo mỗi lần đồng bộ.
/// Nguồn đổi địa chỉ hoặc ra phiên bản mới (ví dụ /api/v3/) thì chỉ sửa cấu hình, không sửa code.
/// </summary>
public class WardSyncSettings
{
    public bool Enabled { get; set; } = true;

    public string DatasetUrl { get; set; } =
        "https://raw.githubusercontent.com/ThangLeQuoc/vietnamese-provinces-database/master/json/simplified_json_generated_data_vn_units.json";

    public string OpenApiBaseUrl { get; set; } = "https://provinces.open-api.vn/api/v2/";

    public int IntervalHours { get; set; } = 24;

    public int TimeoutSeconds { get; set; } = 60;

    /// <summary>Dữ liệu ít hơn số xã/phường này coi là hỏng (cả nước luôn có hàng nghìn đơn vị cấp xã).</summary>
    public int MinWards { get; set; } = 1000;

    /// <summary>
    /// Số xã/phường bị ngừng mà không tìm được xã/phường tiếp nhận vượt quá tỉ lệ này (so với số đang dùng) thì không áp dụng
    /// lần đồng bộ đó: nhiều khả năng nguồn trả dữ liệu sai, không phải một đợt sáp nhập thật (sáp nhập thật có bảng chuyển đổi).
    /// </summary>
    public int MaxUnresolvedRetirePercent { get; set; } = 2;
}
