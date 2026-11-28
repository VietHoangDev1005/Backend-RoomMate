namespace RoomMate.Domain.DTO.ResponseModel;

public record PagedResponse<T>(List<T> Items, int Page, int PageSize, int TotalCount);

public record LandlordSummary(Guid Id, string FullName, string? Phone, string Email);

/// <summary>FR-ADM-04: một trường đã đổi so với bản đã duyệt gần nhất (giá trị dạng JSON).</summary>
public record FieldChange(string Field, string? Approved, string? Current);

/// <summary>FR-ADM-03: tin trong hàng chờ duyệt, xem giống giao diện người dùng kèm thông tin dãy trọ và chủ trọ.</summary>
public record ReviewRoomResponse(RoomResponse Room, PropertyResponse Property, LandlordSummary Landlord, List<FieldChange> Changes);

public record AdminAmenityResponse(int Id, string Code, string NameVi, string NameEn, string? Icon, short SortOrder, bool IsHidden);

public record CampusResponse(
    Guid Id, string SchoolName, string? SchoolShortName, string? SchoolNameEn, string? SchoolLogoUrl,
    string Name, string Address, int WardId, string WardName, string ProvinceName,
    double Latitude, double Longitude, bool IsHidden);

public record CampusImportResult(int Created, int Updated);
