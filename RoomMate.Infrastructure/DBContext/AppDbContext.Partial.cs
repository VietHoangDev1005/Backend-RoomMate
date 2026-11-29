using Microsoft.EntityFrameworkCore;
using RoomMate.Domain.Entities;

namespace RoomMate.Infrastructure.DBContext;

/// <summary>
/// Cấu hình viết tay, bổ sung cho AppDbContext.cs do scaffold sinh ra (không sửa file đó: scaffold lại sẽ ghi đè).
/// Những gì database tự làm (updated_at, CHECK, index biểu thức, trigger) không cần khai báo ở đây.
/// </summary>
public partial class AppDbContext
{
    /// <summary>Hàm f_unaccent của schema (bỏ dấu tiếng Việt); chỉ dùng trong truy vấn LINQ.</summary>
    public static string Unaccent(string input) => throw new NotSupportedException("Only for LINQ to SQL.");

    /// <summary>Hàm f_search_vector của schema: to_tsvector('simple', f_unaccent(text)); chỉ dùng trong truy vấn LINQ.</summary>
    public static NpgsqlTypes.NpgsqlTsVector SearchVector(string text) => throw new NotSupportedException("Only for LINQ to SQL.");

    /// <summary>Mẫu ILIKE "chứa chuỗi" đã escape ký tự đại diện (%, _, \) mà người dùng gõ.</summary>
    public static string ContainsPattern(string query) =>
        "%" + query.Trim().ToLowerInvariant().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDbFunction(typeof(AppDbContext).GetMethod(nameof(Unaccent))!).HasName("f_unaccent").HasSchema("public");
        modelBuilder.HasDbFunction(typeof(AppDbContext).GetMethod(nameof(SearchVector))!).HasName("f_search_vector").HasSchema("public");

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
