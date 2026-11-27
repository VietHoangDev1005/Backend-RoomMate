namespace RoomMate.Domain.Enums;

/// <summary>Giá trị hợp lệ của cột varchar tương ứng; phải khớp CHECK trong database/schema.sql.</summary>
public static class UserRole
{
    public const string Tenant = nameof(Tenant);
    public const string Landlord = nameof(Landlord);
    public const string Admin = nameof(Admin);
}
