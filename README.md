# RoomMate Backend

Backend cho ứng dụng tìm phòng trọ cho sinh viên. Tài liệu yêu cầu: `RoomMate-SRS-Business-Rules.docx`.
Cấu trúc thư mục và quy ước: xem [STRUCTURE.md](STRUCTURE.md).

Công nghệ: .NET 10, EF Core 10 theo **Database-First**, PostgreSQL 18 + PostGIS (Npgsql).
Nguồn chuẩn của database là [database/schema.sql](database/schema.sql) (31 bảng); entity C# được sinh từ database.

## Chạy trên máy

1. Cần PostgreSQL 18 có cài PostGIS. `psql` nằm trong thư mục `bin` của PostgreSQL (ví dụ `D:\PostgreSQL\18\bin`);
   thêm thư mục đó vào PATH hoặc gọi bằng đường dẫn đầy đủ.
2. Copy `RoomMate.Presentation/appsettings.Development.example.json` thành `appsettings.Development.json`, điền mật khẩu
   PostgreSQL và tài khoản Admin (BR-01: Admin được tạo khi API khởi động nếu chưa có).
3. Tạo database và áp schema:

```powershell
psql -h localhost -U postgres -c "CREATE DATABASE roommate_dev"
```

```powershell
psql -h localhost -U postgres -d roommate_dev -v ON_ERROR_STOP=1 -1 -f database/schema.sql
```

4. Kiểm tra schema (toàn bộ dữ liệu thử bị rollback):

```powershell
psql -h localhost -U postgres -d roommate_dev -f database/verify.sql
```

5. Sinh entity (`RoomMate.Domain/Entities`) và `AppDbContext.cs` từ database:

```powershell
dotnet ef dbcontext scaffold "Name=ConnectionStrings:DefaultConnection" Npgsql.EntityFrameworkCore.PostgreSQL --project RoomMate.Infrastructure --startup-project RoomMate.Presentation --context AppDbContext --context-dir DBContext --context-namespace RoomMate.Infrastructure.DBContext --output-dir ../RoomMate.Domain/Entities --namespace RoomMate.Domain.Entities --schema public --no-onconfiguring --force --no-build
```

   Cần `--no-build`: khi chưa có entity thì project chưa build được (`AppDbContext.Partial.cs` và `Program.cs` dùng entity),
   lệnh dùng bản build có sẵn trong `bin/`. Nếu đã xóa `bin/`, chạy lệnh một lần không có `--no-build` lúc entity còn đủ.
   Cảnh báo "Expression index ... cannot be scaffolded" là bình thường: các index đó vẫn nằm trong database.

6. Build rồi chạy API, mở `http://localhost:<cổng>/health`:

```powershell
dotnet run --project RoomMate.Presentation
```

## Database dùng chung cho team trên Supabase (gói Free)

Project Supabase `RoomMate` (ref `pijesgezfmfygpgqsvcm`, vùng Singapore, PostgreSQL 17) đã được áp `database/schema.sql`.
Cả team dùng chung database này thay cho PostgreSQL ở máy.

**Thành viên mới:** chủ project mời vào Organization (Dashboard → Organization settings → Team → Invite), người được mời
nhận email và thấy project. Muốn xem bảng: Dashboard → Table Editor; xem sơ đồ: Database → Schema Visualizer.

**Kết nối backend:** Dashboard → nút **Connect** → chọn **Session pooler** (dùng được trên mạng IPv4, cổng 5432) rồi điền vào
`appsettings.Development.json` (file này không commit) theo dạng Npgsql:

```
Host=aws-<số>-ap-southeast-1.pooler.supabase.com;Port=5432;Database=postgres;Username=postgres.pijesgezfmfygpgqsvcm;Password=<mật khẩu database>;SSL Mode=Require
```

- Mật khẩu database đặt ở Project Settings → Database → Reset database password. Chỉ gửi cho thành viên qua kênh riêng.
- Scaffold từ Supabase dùng đúng lệnh ở bước 5 (đã có `--schema public` để bỏ qua các schema `auth`, `storage` của Supabase).
- Đổi schema trên Supabase: chạy file `database/changes/NNN_*.sql` trong SQL Editor của dashboard, rồi báo cả team scaffold lại.

**Bảo mật:** mọi bảng đã bật RLS (không có policy) và thu quyền của `anon`, `authenticated`, nên Data API công khai của
Supabase không đọc ghi được bảng; backend kết nối bằng role `postgres` (chủ bảng) nên không bị chặn. Data API đã được **tắt** (Integrations → Data API)
vì backend không dùng nó và bảng `spatial_ref_sys`, hàm của PostGIS do Supabase sở hữu nên không thu quyền được bằng SQL.
Không bật lại Data API trừ khi cả team đồng ý cho client gọi thẳng database.

**Giới hạn gói Free (không tốn phí):** database 500 MB; tối đa 2 project đang chạy mỗi organization; project tự **tạm dừng
sau 7 ngày không có truy cập** (dữ liệu vẫn giữ, vào dashboard bấm Restore để chạy lại); không có sao lưu tự động, nên tự
`pg_dump` định kỳ (NFR-14).

## Đổi database

1. Viết file `database/changes/NNN_mo_ta.sql` (ALTER TABLE...), chạy nó trên database, và sửa `database/schema.sql` cho khớp
   (schema.sql luôn tạo được database mới từ đầu).
2. Sinh lại entity và `AppDbContext.cs` bằng lệnh ở bước 5 phía trên (không sửa tay các file này; cấu hình viết tay
   nằm ở `AppDbContext.Partial.cs`).

3. Thêm giá trị mới cho cột kiểu "enum" thì sửa cả CHECK trong schema.sql và lớp hằng số trong `RoomMate.Domain/Enums`.
4. Chạy lại `database/verify.sql`.

## Quy ước dữ liệu

- Khóa chính `uuid` sinh bằng `uuidv7()` của PostgreSQL; `messages`, `room_events`, `external_logs` dùng `bigint` tự tăng.
- Thời gian `timestamptz` lưu UTC; client tự đổi sang giờ người dùng khi hiển thị. Ngày dùng `date`; tiền dùng `bigint` (VNĐ).
- Giá trị kiểu enum lưu `varchar`, danh sách hợp lệ nằm trong CHECK; code dùng hằng số trong `RoomMate.Domain/Enums`.
- `created_at` có giá trị mặc định `now()`, `updated_at` do trigger `set_updated_at` gán.
- Xóa mềm (`deleted_at`) cho `users`, `properties`, `rooms`, `shared_expenses`; EF tự lọc bằng query filter.
- Vị trí `geography(point, 4326)` có index GIST. NetTopologySuite: `new Point(kinhDo, viDo) { SRID = 4326 }`.
- Business rule nào kiểm tra được ở database thì có CHECK, unique index có điều kiện hoặc trigger.
  Tên ràng buộc và BR tương ứng ghi ngay trong schema.sql; comment của bảng và cột được scaffold thành XML doc của entity.
- Không có bản nháp tin đăng trên server: client giữ bản nháp, phòng được tạo khi gửi duyệt.
