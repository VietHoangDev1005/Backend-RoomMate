namespace RoomMate.Domain.Entities;

/// <summary>Bổ sung viết tay cho User.cs do scaffold sinh ra (scaffold lại không ghi đè file này).</summary>
public partial class User
{
    /// <summary>
    /// Cột muted_push_types NOT NULL DEFAULT '{}': EF bắt buộc giá trị khác null khi thêm mới, nên mọi User tạo trong code
    /// (đăng ký, tạo Admin) bắt đầu với danh sách rỗng. Đọc từ database thì EF ghi đè bằng giá trị thật.
    /// </summary>
    public User() => MutedPushTypes = [];
}
