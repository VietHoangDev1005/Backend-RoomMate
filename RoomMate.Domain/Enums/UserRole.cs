namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class UserRole
{
    public const string Tenant = nameof(Tenant);
    public const string Landlord = nameof(Landlord);
    public const string Staff = nameof(Staff);
    public const string Admin = nameof(Admin);

    /// <summary>Dùng trong [Authorize(Roles = ...)]: chức năng kiểm duyệt mà cả Admin và Staff (CSKH) đều làm được.</summary>
    public const string AdminOrStaff = Admin + "," + Staff;
}
