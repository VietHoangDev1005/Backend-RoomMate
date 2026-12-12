# RoomMate Backend

Backend cho ứng dụng tìm phòng trọ cho sinh viên. Yêu cầu và quy tắc nghiệp vụ: `RoomMate-SRS-Business-Rules.docx`.
Cấu trúc thư mục: [STRUCTURE.md](STRUCTURE.md).

- .NET 10, EF Core 10 theo **Database-First**, PostgreSQL + PostGIS, Redis (OTP), SignalR (realtime), FCM (thông báo đẩy).
- Database chuẩn: [database/schema.sql](database/schema.sql); entity C# sinh từ database, không sửa tay.
- Hệ thống chỉ dùng **tiếng Anh** (dữ liệu, thông báo, lỗi). Người dùng cần tiếng Việt thì dịch bằng trình duyệt.

## Chạy trên máy

1. Cần PostgreSQL có PostGIS. Tạo `RoomMate.Presentation/appsettings.Development.json` (mẫu: `appsettings.Development.example.json`),
   điền chuỗi kết nối và các key ở mục **Cấu hình**. File này không commit.
2. Tạo database và áp schema:

```powershell
psql -h localhost -U postgres -c "CREATE DATABASE roommate_dev"
```

```powershell
psql -h localhost -U postgres -d roommate_dev -v ON_ERROR_STOP=1 -1 -f database/schema.sql
```

3. Chạy API (thử API trên trình duyệt: http://localhost:5163/swagger; tài liệu API: `/openapi/v1.json`; kiểm tra sống: `/health`).
   Swagger UI chỉ bật ở môi trường Development. API cần đăng nhập có ổ khóa: gọi `POST /api/auth/login`, chép `content.accessToken`,
   bấm **Authorize** rồi dán token (không gõ chữ `Bearer`). Token sống 15 phút, hết hạn thì đăng nhập lại.

```powershell
dotnet run --project RoomMate.Presentation
```

4. Chạy test (dùng PostgreSQL ở máy, OTP lưu trong bộ nhớ, không đụng Supabase hay Upstash):

```powershell
dotnet test RoomMate.Tests
```

## Cấu hình

Key thật để trong `appsettings.Development.json` hoặc biến môi trường (dạng `Muc__Khoa`, ví dụ `Cloudinary__ApiSecret`).
Thiếu key của dịch vụ phụ thì API vẫn chạy, in `[WARN]` và chỉ chức năng đó báo lỗi.

| Mục | Khóa cần điền | Lấy ở đâu |
|---|---|---|
| `ConnectionStrings` | `DefaultConnection`, `Redis` | Supabase → Connect → Session pooler; Upstash → Redis |
| `Jwt` | `Key` | Tự đặt chuỗi ngẫu nhiên dài |
| `SmtpSettings` | `Username`, `Password`, `SenderEmail` | Gmail → App password |
| `Firebase` | `CredentialPath` (máy) hoặc `CredentialJson` (server) | Firebase Console → Service accounts |
| `Cloudinary` | `CloudName`, `ApiKey`, `ApiSecret` | Cloudinary Console → API Keys |
| `Gemini` | `ApiKey` | Google AI Studio → Get API key |
| `OpenRouteService` | `ApiKey` | HeiGIT (api.heigit.org) |
| `GoogleAuth` | `WebClientId`, `AndroidClientId` | https://console.cloud.google.com/auth/clients |
| `FacebookAuth` | `AppId`, `AppSecret` | https://developers.facebook.com/apps → App settings → Basic |
| `SePay` | `WebhookApiKey`, tài khoản nhận | SePay (đang tạm dừng) |

Các khóa có chữ `Secret`, `Password`, `Key` là bí mật: không commit, không gửi qua chat.

## Quy trình Git

- `main`: bản ổn định, chỉ nhận merge từ `develop` khi CI xanh.
- `develop`: nhánh tích hợp; mỗi chức năng làm trên `feature/<ten>` tạo từ `develop`, xong thì merge (hoặc mở Pull Request) vào `develop`.
- Commit bằng tiếng Anh: `feat(scope): ...`, `fix(scope): ...`, `test(scope): ...`, `docs: ...`.
- CI ([.github/workflows/ci.yml](.github/workflows/ci.yml)) build và chạy toàn bộ test mỗi lần push hoặc mở Pull Request vào `develop`, `main`.

## Quy ước response

Mọi API (trừ `/health`) trả cùng một dạng ([APIResponse.cs](RoomMate.Domain/DTO/APIResponse.cs)):

```json
{ "statusCode": 200, "message": "Success", "content": { }, "error": null }
{ "statusCode": 400, "message": "One or more fields are invalid.", "content": null,
  "error": { "code": "VALIDATION_FAILED", "errors": { "email": ["..."] }, "retryAfterSeconds": null } }
```

App, web rẽ nhánh và hiển thị lỗi theo `error.code`. Controller chỉ trả dữ liệu; lỗi thì `throw new AppException(status, code, message)`.

## Chức năng và API

Chi tiết từng API xem ở Swagger UI (`/swagger`) hoặc `/openapi/v1.json`; quy tắc nghiệp vụ xem SRS.

| Nhóm | Đường dẫn chính |
|---|---|
| Tài khoản, đăng nhập (email/OTP, Google, Facebook) | `/api/auth/*`, `/api/users/me` |
| Đăng tin (dãy trọ, phòng, thống kê phòng) | `/api/landlord/properties`, `/api/landlord/rooms`, `/api/landlord/rooms/{id}/stats` |
| Tìm phòng, bản đồ, lưu tin | `/api/rooms`, `/api/rooms/map`, `/api/users/me/saved-rooms` |
| Danh mục (tỉnh/xã, trường, tiện ích) | `/api/locations/*`, `/api/campuses`, `/api/amenities` |
| Lịch xem phòng | `/api/rooms/{id}/appointments`, `/api/appointments/*` |
| Đánh giá | `/api/rooms/{id}/reviews`, `/api/reviews/*` |
| Chat, chặn, báo cáo | `/api/conversations/*`, `/api/reports` |
| Thông báo (realtime `/hubs/realtime`, đẩy FCM) | `/api/notifications/*` |
| Lượt thuê, phòng của tôi | `/api/tenancies/*`, `/api/users/me/tenancy` |
| Ở ghép (hồ sơ, gợi ý theo điểm hợp nhau, lời mời, ẩn hồ sơ) | `/api/roommates/profile`, `/api/roommates/suggestions`, `/api/roommates/{userId}`, `/api/roommates/invitations/*`, `/api/roommates/hidden` |
| AI (tìm bằng câu nói, đọc đồng hồ, viết mô tả) | `/api/ai/search`, `/api/ai/meter-reading`, `/api/ai/listing-description` |
| Chỉ số điện nước, hóa đơn, thanh toán | `/api/tenancies/{id}/meter-readings`, `/api/tenancies/{id}/invoices`, `/api/invoices/*` |
| Chia tiền chung (chi tiêu, số dư, trả nợ) | `/api/tenancies/{id}/expenses`, `/api/tenancies/{id}/balances`, `/api/expenses/*`, `/api/settlements/*` |
| Quản trị (Admin, Staff) | `/api/admin/*` |
| Tải ảnh (chữ ký Cloudinary) | `/api/uploads/signature` |

### Tải ảnh

Ảnh không đi qua API (NFR-09). App nén ảnh về cạnh dài tối đa 1.600 px, xin chữ ký ở `POST /api/uploads/signature`
với `{ "purpose": "Avatar" | "Room" | "Chat" | "Meter" | "PaymentProof" }`, rồi gửi `multipart/form-data` thẳng tới `uploadUrl`:
`file`, `api_key`, `timestamp`, `signature`, `folder`, `allowed_formats`, `transformation` (đúng giá trị API trả về).
Cloudinary trả `secure_url`, `public_id`; app gửi lại cho API tương ứng (hồ sơ, tin nhắn, phòng...).

- Chữ ký khóa thư mục `roommate/<loại>/<id người tải>`, chỉ nhận JPG/PNG/WEBP và thu nhỏ ngay khi nhận (ảnh đại diện 800 px, còn lại 1.600 px), nên ảnh lưu trên Cloudinary không còn EXIF.
- `Room` chỉ Chủ trọ; `Chat`, `Meter` cho Người thuê và Chủ trọ; `PaymentProof` chỉ Người thuê; `Avatar` mọi tài khoản. Sai vai trò trả 403 `FORBIDDEN`.
- Một chữ ký dùng cho nhiều ảnh cùng loại trong 1 giờ (`expiresAt`). Mỗi ảnh tối đa `maxBytes` (5 MB, BR-12): app kiểm trước khi tải.
- Chưa điền mục `Cloudinary` thì API trả 503 `UPLOAD_UNAVAILABLE`.

Job nền (BackgroundService): dọn tài khoản chưa xác minh, bảo trì tin đăng, đồng bộ xã/phường, tính thời gian đi tới trường,
trạng thái lịch xem, nhắc thông báo, lập hóa đơn và nhắc hạn, ở ghép (hết hạn lời mời, tự tắt hồ sơ cũ, báo hồ sơ mới hợp).
Admin xem tình trạng ở `/api/admin/jobs`.

## Database

- Đổi schema: viết `database/changes/NNN_mo_ta.sql`, sửa `database/schema.sql` cho khớp, chạy `database/verify.sql`,
  rồi sinh lại entity:

```powershell
dotnet ef dbcontext scaffold "Name=ConnectionStrings:DefaultConnection" Npgsql.EntityFrameworkCore.PostgreSQL --project RoomMate.Infrastructure --startup-project RoomMate.Presentation --context AppDbContext --context-dir DBContext --context-namespace RoomMate.Infrastructure.DBContext --output-dir ../RoomMate.Domain/Entities --namespace RoomMate.Domain.Entities --schema public --no-onconfiguring --force --no-build
```

- Cấu hình EF viết tay nằm ở `AppDbContext.Partial.cs`; giá trị "enum" là hằng số trong `RoomMate.Domain/Enums`, khớp CHECK trong schema.
- **Supabase** (database dùng chung của team, project `pijesgezfmfygpgqsvcm`): kết nối bằng Session pooler; đổi schema thì
  chạy file `database/changes/NNN_*.sql` trong SQL Editor rồi báo team. Data API đã tắt, mọi bảng bật RLS; gói Free tự tạm
  dừng sau 7 ngày không dùng (vào dashboard bấm Restore).
- Quy ước: khóa chính `uuidv7()`; thời gian `timestamptz` (UTC); tiền `bigint` (VNĐ); xóa mềm bằng `deleted_at` cho `users`,
  `properties`, `rooms`, `shared_expenses`.
