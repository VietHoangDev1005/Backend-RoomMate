namespace RoomMate.Domain.DTO.RequestModel;

/// <summary>UpdatedAt là giá trị room.updatedAt Admin thấy khi xem tin: tin bị chủ trọ sửa sau đó thì không duyệt nhầm bản cũ (409).</summary>
public record ApproveRoomRequest(DateTime? UpdatedAt);

/// <summary>BR-18: ít nhất một lý do (WrongPhotos, WrongInformation, Violation, Duplicate, Other), ghi chú tùy chọn.</summary>
public record RejectRoomRequest(DateTime? UpdatedAt, List<string>? Reasons, string? Note);

/// <summary>BR-80: tạm ẩn tin đã duyệt, bắt buộc có lý do.</summary>
public record SuspendRoomRequest(string? Reason);

public record AmenityRequest(string? Code, string? NameVi, string? NameEn, string? Icon, short? SortOrder);

public record CampusRequest(
    string? SchoolName, string? SchoolShortName, string? SchoolNameEn, string? SchoolLogoUrl,
    string? Name, string? Address, int? WardId, double? Latitude, double? Longitude);

/// <summary>BR-83: danh mục chỉ ẩn hoặc hiện lại, không xóa.</summary>
public record VisibilityRequest(bool IsHidden);
