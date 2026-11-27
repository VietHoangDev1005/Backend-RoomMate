using Microsoft.EntityFrameworkCore;
using RoomMate.Domain.Entities;

namespace RoomMate.Infrastructure.DBContext;

/// <summary>
/// Cấu hình viết tay, bổ sung cho AppDbContext.cs do scaffold sinh ra (không sửa file đó: scaffold lại sẽ ghi đè).
/// Những gì database tự làm (updated_at, CHECK, index biểu thức, trigger) không cần khai báo ở đây.
/// </summary>
public partial class AppDbContext
{
    partial void OnModelCreatingPartial(ModelBuilder modelBuilder)
    {
        // Xóa mềm: bản ghi có deleted_at bị lọc khỏi mọi truy vấn.
        // Chỗ cần thấy cả bản ghi đã xóa thì gọi IgnoreQueryFilters(), ví dụ danh sách tin đã lưu (nhãn "Không còn hiển thị"),
        // lịch sử đơn đẩy tin và lịch hẹn của phòng đã xóa.
        modelBuilder.Entity<User>().HasQueryFilter(x => x.DeletedAt == null);
        modelBuilder.Entity<Property>().HasQueryFilter(x => x.DeletedAt == null);
        modelBuilder.Entity<Room>().HasQueryFilter(x => x.DeletedAt == null);
        modelBuilder.Entity<SharedExpense>().HasQueryFilter(x => x.DeletedAt == null);

        // Concurrency token = cột hệ thống xmin của PostgreSQL: chống xử lý webhook SePay đồng thời và ghi đè hóa đơn.
        modelBuilder.Entity<BoostOrder>().Property<uint>("Version").IsRowVersion();
        modelBuilder.Entity<Invoice>().Property<uint>("Version").IsRowVersion();
    }
}
