namespace RoomMate.Application.ServiceInterfaces;

public record DivisionProvince(int Code, string Name, string DivisionType);

public record DivisionWard(int Code, string Name, string DivisionType, int ProvinceCode);

/// <summary>Toàn bộ danh mục hiện hành tại nguồn chính, kèm ghi chú chỗ lệch với nguồn đối chiếu (không chặn đồng bộ).</summary>
public record DivisionSnapshot(List<DivisionProvince> Provinces, List<DivisionWard> Wards, List<string> CrossCheckNotes);

/// <summary>Nguồn danh mục đơn vị hành chính.</summary>
public interface IAdministrativeDivisionSource
{
    Task<DivisionSnapshot> FetchAsync(CancellationToken ct);

    /// <summary>
    /// Mã xã/phường hiện hành đã tiếp nhận xã/phường cũ (<paramref name="legacyCode"/>, <paramref name="legacyName"/>), đã đối chiếu
    /// hai chiều: tra cũ sang mới, rồi kiểm tra danh sách xã cũ của xã mới có đúng mã và tên đó. Rỗng nếu không xác định được.
    /// </summary>
    Task<List<int>> FindVerifiedSuccessorsAsync(int legacyCode, string legacyName, CancellationToken ct);
}

public record WardSyncResult(
    DateTime SyncedAt, int Provinces, int ActiveWards, int Added, int Updated, int Reactivated, int Retired, int RetiredWithoutSuccessor,
    List<string> Warnings);

public interface IWardSyncService
{
    /// <summary>
    /// Lấy danh mục từ nguồn, kiểm tra kỹ rồi áp dụng trong một transaction: thêm mới, cập nhật tên/tỉnh, đánh dấu xã/phường
    /// không còn trong danh mục là đã ngừng kèm xã/phường tiếp nhận. Dữ liệu không qua được kiểm tra thì không đổi gì (502).
    /// </summary>
    Task<WardSyncResult> SyncAsync(CancellationToken ct);
}
