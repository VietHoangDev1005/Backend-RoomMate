# RoomMate Backend: cấu trúc dự án

Cùng cách tổ chức với TaskFlow: 4 project ở thư mục gốc, không dùng CQRS/MediatR, logic nghiệp vụ nằm trong `Services`.
Database theo **Database-First**: viết SQL trước, entity C# sinh từ database bằng `dotnet ef dbcontext scaffold`.

```
RoomMate.slnx
database/
├── schema.sql                nguồn chuẩn của database: 30 bảng, CHECK, index, trigger, dữ liệu khởi tạo
├── verify.sql                kiểm tra nhanh schema (dữ liệu thử bị rollback)
└── changes/                  script thay đổi database sau này (NNN_mo_ta.sql)
RoomMate.Domain/
├── Entities/                 entity do scaffold sinh ra, không sửa tay
├── Enums/                    hằng số chuỗi khớp CHECK trong schema.sql (UserRole, RoomStatus...)
├── DTO/
│   ├── RequestModel/         dữ liệu client gửi lên
│   └── ResponseModel/        dữ liệu trả về client
├── Exceptions/               lỗi nghiệp vụ (NotFound, Forbidden, Conflict...)
├── Constants/                hằng số và giới hạn nghiệp vụ lấy từ SRS
└── Settings/                 lớp cấu hình (Jwt, Smtp, Gemini, BoostPackages...)
RoomMate.Application/
├── RepositoryInterfaces/     interface repository (IRoomRepository, IUnitOfWork...)
├── ServiceInterfaces/        interface service (IAuthService, IEmailSender...)
├── Services/                 logic nghiệp vụ
└── Validators/               kiểm tra dữ liệu đầu vào
RoomMate.Infrastructure/
├── DBContext/
│   ├── AppDbContext.cs       do scaffold sinh ra, không sửa tay
│   └── AppDbContext.Partial.cs  cấu hình viết tay: query filter xóa mềm, concurrency token xmin
├── Repositories/             cài đặt repository
├── Services/                 service kỹ thuật dùng DB/JWT (TokenService...)
└── ExternalServices/         dịch vụ bên ngoài: SMTP, Gemini, OpenRouteService, Cloudinary, FCM, SePay
RoomMate.Tests/               test tích hợp: gọi API thật trên database roommate_test ở máy
RoomMate.Presentation/
├── Controllers/              API controller
├── Hubs/                     SignalR hub (chat)
├── Middlewares/              bắt lỗi, ghi log request
├── Filters/                  bộ lọc cho controller
├── Helpers/                  hàm tiện ích cho controller
├── BackgroundServices/       job nền (xóa tài khoản chưa xác minh, hết hạn lịch hẹn...)
├── Program.cs                đăng ký AppDbContext, AddApplication(), AddInfrastructure(), tạo Admin (BR-01)
└── appsettings*.json         chuỗi kết nối, tài khoản Admin, gói đẩy tin (BR-90)
```

## Phụ thuộc giữa các project

```
Presentation ──► Application ──► Domain
      └──► Infrastructure ──► Application
```

Domain không tham chiếu project nào (chỉ dùng NetTopologySuite cho kiểu `Point`). Application chỉ biết Domain và dùng interface.
Infrastructure cài đặt các interface đó.

## Cấu hình trên máy

Copy `RoomMate.Presentation/appsettings.Development.example.json` thành `appsettings.Development.json` rồi điền mật khẩu
PostgreSQL và tài khoản Admin. File này nằm trong `.gitignore`. Khi deploy dùng biến môi trường
`ConnectionStrings__DefaultConnection`, `Admin__Email`, `Admin__Password`.

## 30 bảng theo nhóm

OTP không có bảng: mã, số lần nhập sai, số lần gửi theo email và IP, mốc khóa email lưu trên Redis
(`RoomMate.Infrastructure/Repositories/RedisOtpStore.cs`).


| Nhóm | Bảng |
|---|---|
| Địa giới và trường | `wards` (kèm tỉnh/thành), `campuses` (kèm thông tin trường), `amenities` |
| Tài khoản | `users` (kèm tài khoản nhận tiền), `refresh_tokens` (kèm token FCM) |
| Dãy trọ và phòng | `properties`, `rooms` (ảnh, tiện ích, bản đã duyệt, thời gian đẩy), `property_campus_travel`, `room_events` |
| Đẩy tin | `boost_orders`, `payment_webhook_logs` (gói và giá trong appsettings) |
| Tương tác | `favorites`, `appointments`, `conversations` (kèm lời mời ở ghép), `messages`, `user_blocks`, `reviews`, `reports`, `notifications` |
| Thuê và hóa đơn | `tenancies` (kèm mã mời), `tenancy_members` (kèm lời mời), `meter_readings`, `invoices`, `invoice_items`, `invoice_payments` |
| Ở ghép và chia tiền | `roommate_profiles`, `shared_expenses` (chi tiêu và trả nợ), `expense_shares` |
| Hệ thống | `external_logs` (log AI, cache tìm kiếm AI, đếm hạn mức), `audit_logs` (nhật ký Admin, lịch sử chi tiêu) |

## Việc database tự làm (trigger, hàm)

- `f_unaccent`, `f_search_vector`: tìm không dấu. Truy vấn phải dùng đúng biểu thức của index:
  `f_search_vector(title || ' ' || description)` cho phòng, `f_search_vector(name || ' ' || address_line)` cho dãy trọ.
- Index trigram trên tên trường của `campuses` (tìm kiếm AI so khớp tên trường).
- `set_updated_at`: tự gán `updated_at`.
- `end_tenancy_members`: lượt thuê chuyển `Ended` thì mọi thành viên chuyển `Left`, lời mời đang chờ bị xóa.
- `prevent_audit_log_change`: chặn UPDATE / DELETE trên `audit_logs` (BR-81).
