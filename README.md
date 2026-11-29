# RoomMate Backend

Backend cho ứng dụng tìm phòng trọ cho sinh viên. Tài liệu yêu cầu: `RoomMate-SRS-Business-Rules.docx`.
Cấu trúc thư mục và quy ước: xem [STRUCTURE.md](STRUCTURE.md).

Công nghệ: .NET 10, EF Core 10 theo **Database-First**, PostgreSQL 18 + PostGIS (Npgsql).
Nguồn chuẩn của database là [database/schema.sql](database/schema.sql) (30 bảng); entity C# được sinh từ database.
OTP (mã, số lần nhập sai, số lần gửi, mốc khóa) lưu trên **Redis** (Upstash), không có bảng trong database.

## Quy trình Git của team

| Nhánh | Vai trò |
|---|---|
| `main` | Bản ổn định. Chỉ nhận merge từ `develop` khi CI của `develop` xanh |
| `develop` | Nhánh tích hợp chính: mọi chức năng gộp vào đây, CI (`.github/workflows/ci.yml`) build và chạy toàn bộ test |
| `feature/<ten-chuc-nang>` | Mỗi chức năng một nhánh, tạo từ `develop`, ví dụ `feature/listing-properties-rooms` |

1. Bắt đầu chức năng mới: lấy `develop` mới nhất rồi tạo nhánh từ đó.

```powershell
git checkout develop
```

```powershell
git pull origin develop
```

```powershell
git checkout -b feature/ten-chuc-nang
```

2. Trong lúc làm, thường xuyên kéo `develop` về và merge vào nhánh của mình (sửa xung đột ở nhánh mình, không sửa trên `develop`):

```powershell
git pull origin develop
```

3. Chạy `dotnet test` trên máy, commit bằng tiếng Anh theo dạng `feat(scope): ...`, `fix(scope): ...`, `test(scope): ...`,
   `docs: ...`, rồi push nhánh và mở **Pull Request vào `develop`**. CI phải xanh mới merge.
4. Khi `develop` xanh và đã kiểm tra đủ, mở Pull Request `develop` → `main`.
5. Không push thẳng lên `develop` hay `main`; không commit `appsettings.Development.json` hay bất kỳ khóa bí mật nào.

CI chạy trên GitHub với PostgreSQL + PostGIS và Redis riêng (không đụng Supabase hay Upstash). Nên bật trên GitHub
(Settings → Branches → Add branch ruleset) cho `develop` và `main`: bắt buộc Pull Request và bắt buộc check `CI / test` đạt.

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

## Quy ước response cho FE (`APIResponse`)

Mọi API (trừ `/health`) trả cùng một dạng, khai báo ở `RoomMate.Domain/DTO/APIResponse.cs`:

```json
{ "statusCode": 200, "message": "Success", "content": { "...": "dữ liệu" }, "error": null }
{ "statusCode": 400, "message": "One or more fields are invalid.", "content": null,
  "error": { "code": "VALIDATION_FAILED", "errors": { "email": ["..."] }, "retryAfterSeconds": null } }
```

- `statusCode` luôn trùng mã HTTP. `message` là tiếng Anh: thành công là `Success`, hoặc `Created successfully` khi trả 201.
- Thành công: `content` là dữ liệu (object, mảng, trang kết quả) và `error = null`. API không có dữ liệu trả 200 với `content = null`; không dùng 204.
- Lỗi: `content = null`, `error.code` là mã cố định để FE dịch và rẽ nhánh, `error.errors` là lỗi theo từng trường, `error.retryAfterSeconds` là số giây phải chờ (429).
- Controller chỉ trả `Ok(data)` / `CreatedAtAction(...)` / `NoContent()`; `ApiResponseFilter` tự bọc. Lỗi thì `throw new AppException(status, code, message)`,
  `ExceptionMiddleware` đổi ra cùng dạng; body JSON sai cú pháp (VALIDATION_FAILED), 401 UNAUTHORIZED và 403 FORBIDDEN cũng vậy.

## Tài khoản và xác thực (FR-AUTH-01 đến FR-AUTH-10)

| Endpoint | Việc |
|---|---|
| `POST /api/auth/register` | `{ role: "Tenant"/"Landlord", email, password, fullName, phone?, acceptTerms: true }` → lưu tài khoản chưa xác minh, gửi mã 6 số. Trả 201 kèm `expiresAt`, `resendAvailableAt`, `sendsRemaining` |
| `POST /api/auth/register/resend-otp` | `{ email }` → gửi mã mới |
| `POST /api/auth/register/verify-otp` | `{ email, code }` → kích hoạt tài khoản và trả access token (15 phút) + refresh token |
| `POST /api/auth/login` | `{ account, password }` (account là email hoặc số điện thoại) → token. Sai 5 lần liên tiếp khóa 15 phút; sai tài khoản hay mật khẩu đều báo chung `INVALID_CREDENTIALS` |
| `POST /api/auth/refresh` | `{ refreshToken }` → cặp token mới, token cũ bị thu hồi; dùng lại token cũ thì mọi phiên bị thu hồi |
| `POST /api/auth/logout` | `{ refreshToken }` → 200, đăng xuất thiết bị hiện tại |
| `POST /api/auth/logout-all` | Header `Authorization: Bearer <accessToken>` → 200, đăng xuất mọi thiết bị |
| `POST /api/auth/password/forgot` | `{ account }` → gửi mã đặt lại mật khẩu về email của tài khoản (trả email đã che) |
| `POST /api/auth/password/reset` | `{ account, code, newPassword }` → đặt mật khẩu mới, thu hồi mọi phiên, bỏ khóa đăng nhập |
| `POST /api/auth/password/change` | Bearer + `{ currentPassword, newPassword }` → token mới cho thiết bị này, các thiết bị khác bị đăng xuất |
| `GET /api/users/me` | Bearer → hồ sơ (FR-AUTH-06) |
| `PUT /api/users/me` | Bearer + `{ fullName, phone?, avatarUrl?, gender?, dateOfBirth?, campusId? }` → sửa hồ sơ; chỉ Người thuê chọn cơ sở trường; Chủ trọ bắt buộc có số điện thoại |
| `DELETE /api/users/me` | Bearer + `{ password }` → xóa mềm (BR-08); bị chặn khi đang ở lượt thuê hoạt động hoặc còn số dư chia tiền |
| `GET/PUT/DELETE /api/users/me/payout-account` | Bearer → tài khoản nhận tiền VietQR (FR-AUTH-07); tên chủ tài khoản tự chuyển thành chữ in hoa không dấu |
| `POST /api/users/me/email/change` | Bearer + `{ newEmail, currentPassword }` → gửi mã xác nhận về email mới (FR-AUTH-08) |
| `POST /api/users/me/email/verify` | Bearer + `{ newEmail, code }` → đổi email |

**Job nền (BackgroundService, không dùng Hangfire):** `UnverifiedAccountCleanupJob` chạy khi API khởi động và mỗi giờ,
xóa hẳn tài khoản chưa xác minh đã tạo quá 12 giờ (BR-09, `Otp:UnverifiedAccountLifetimeHours`).

Lỗi theo quy ước `APIResponse` (mục bên dưới), FE dịch theo `error.code`; 429 kèm header `Retry-After`.
Quy tắc: mã hết hạn sau 60 giây (nhập đúng cũng không được); chỉ mã mới nhất dùng được; mỗi mã sai 5 lần thì hết hiệu lực;
gửi lại cách nhau 60 giây; mỗi email và mỗi IP gửi tối đa 5 lần trong 24 giờ; lần gửi thứ 6 (hoặc mã thứ 5 bị nhập sai 5 lần)
khóa email 24 giờ và xóa bản ghi đăng ký chưa xác minh. Các con số nằm ở mục `Otp` trong `appsettings.json`.

Cấu hình bắt buộc (trong `appsettings.Development.json` hoặc biến môi trường): `ConnectionStrings:Redis` (chuỗi kết nối
StackExchange.Redis của Upstash, giữ `abortConnect=False`), `Jwt:Key` (≥ 32 ký tự),
`SmtpSettings` (`Server`, `Port`, `SenderName`, `SenderEmail`, `Username`, `Password`, `EnableSsl`). Với Gmail, `Password` là
**App password 16 ký tự** (Google Account → Security → 2-Step Verification → App passwords). Ở máy dev, để trống
`SmtpSettings:Password` thì email (kèm mã) được ghi ra log thay vì gửi.

**Test:** `dotnet test` chạy API thật trên database riêng `roommate_test` ở PostgreSQL trên máy (tạo lại từ `database/schema.sql`
mỗi lần chạy, lấy chuỗi kết nối từ `ConnectionStrings:LocalConnection` hoặc biến môi trường `ROOMMATE_TEST_DB`), với email và
đồng hồ giả. OTP dùng Redis thật trong `ConnectionStrings:Redis` với tiền tố khóa riêng cho mỗi lần chạy, xóa sạch khi xong.
Test không bao giờ chạy trên Supabase. Redis lỗi thì API trả 503 `SERVICE_UNAVAILABLE`.

## Đăng nhập Google, Facebook (FR-AUTH-10, BR-84a)

App (Flutter) và web (React) dùng SDK của Google/Facebook để người dùng đăng nhập, lấy token rồi gửi cho backend. Backend kiểm tra
token cấp cho đúng app RoomMate, rồi trả phiên RoomMate (`accessToken`, `refreshToken`) giống đăng nhập bằng mật khẩu.

| Endpoint | Gửi |
|---|---|
| `POST /api/auth/google` | `{ token: <ID token của Google>, role?, phone?, acceptTerms? }` |
| `POST /api/auth/facebook` | `{ token: <access token của Facebook>, role?, phone?, acceptTerms? }` |

- Đã gắn Google/Facebook với tài khoản: đăng nhập luôn (nhận ra theo mã người dùng bên đó, đổi email bên đó cũng không sao).
- Email (đã được Google/Facebook xác minh) trùng tài khoản RoomMate có sẵn: gắn vào tài khoản đó, mật khẩu cũ vẫn dùng được.
- Chưa có tài khoản: lần đầu trả 400 `REGISTRATION_REQUIRED`. App hỏi vai trò (Chủ trọ nhập thêm số điện thoại), người dùng đồng ý
  điều khoản, rồi gửi lại cùng token kèm `role`, `phone`, `acceptTerms: true` để tạo tài khoản đã xác minh (không cần OTP).
- Lỗi: 401 `INVALID_EXTERNAL_TOKEN` (token sai, hết hạn, của app khác), 400 `EXTERNAL_EMAIL_REQUIRED` (Facebook không chia sẻ email),
  400 `EXTERNAL_EMAIL_NOT_VERIFIED`, 409 `EXTERNAL_ACCOUNT_CONFLICT` (email đã gắn tài khoản Google/Facebook khác), 403 `ACCOUNT_LOCKED`,
  503 `EXTERNAL_LOGIN_NOT_CONFIGURED` (chưa điền key), 503 `EXTERNAL_PROVIDER_UNAVAILABLE`.
- Tài khoản tạo bằng Google/Facebook chưa có mật khẩu: muốn đăng nhập bằng mật khẩu (hoặc đổi email, xóa tài khoản, việc cần nhập
  mật khẩu) thì dùng Quên mật khẩu để đặt.

### Lấy key Google (miễn phí)

1. Vào https://console.cloud.google.com, tạo project `RoomMate` (hoặc dùng project của Firebase).
2. **APIs & Services → OAuth consent screen** (giao diện mới tên **Google Auth Platform**): App name `RoomMate`, email hỗ trợ,
   Audience **External**. Data access chỉ cần `openid`, `email`, `profile` (không phải xin Google duyệt). Khi app còn ở trạng thái
   *Testing*, thêm email người test vào **Test users**; bấm **Publish app** khi chạy thật.
3. **Clients → Create client**:
   - **Web application** (bắt buộc): Authorized JavaScript origins thêm `http://localhost:5173` (web React lúc dev) và tên miền thật.
     Thêm Authorized redirect URI `https://developers.google.com/oauthplayground` để tự thử (bước 5). Chép **Client ID**.
   - **Android**: package name của app Flutter (ví dụ `com.roommate.app`) và SHA-1 của khóa ký. Lấy SHA-1 bản debug:
     `keytool -list -v -keystore %USERPROFILE%\.android\debug.keystore -alias androiddebugkey -storepass android -keypass android`
     (bản phát hành dùng SHA-1 của khóa release hoặc của Google Play).
4. Điền vào `RoomMate.Presentation/appsettings.Development.json` (không đưa lên git):
   `"ExternalAuth": { "Google": { "ClientIds": [ "<Web client ID>", "<Android client ID>" ] } }`.
   Backend chỉ cần Client ID (kiểm tra chữ ký bằng khóa công khai của Google), không cần Client Secret.
   App Flutter dùng gói `google_sign_in` với `serverClientId = <Web client ID>` để `idToken` có audience là Web client ID.
   Web React dùng Google Identity Services (ví dụ `@react-oauth/google`, nút `GoogleLogin`): `credential` chính là ID token.
5. Tự thử không cần app: mở https://developers.google.com/oauthplayground, bánh răng → *Use your own OAuth credentials* → nhập Web
   client ID và Client secret; chọn scope `openid email profile` → Authorize → Exchange → chép `id_token` → gửi vào
   `POST /api/auth/google` trên Swagger.

### Lấy key Facebook (miễn phí)

1. Vào https://developers.facebook.com → **My Apps → Create App** → use case **Authenticate and request data from users with
   Facebook Login**, tên `RoomMate`.
2. **App settings → Basic**: chép **App ID** và **App Secret** (bấm Show). Điền Privacy Policy URL, User data deletion (URL hoặc
   hướng dẫn), category; **Add platform**: *Android* (package name, class name của MainActivity, key hash) và *Website* (Site URL).
   Key hash bản debug: `keytool -exportcert -alias androiddebugkey -keystore %USERPROFILE%\.android\debug.keystore | openssl sha1 -binary | openssl base64`
   (mật khẩu `android`).
3. **Use cases → Facebook Login → Customize → Permissions**: thêm `email` (cùng `public_profile` có sẵn). Hai quyền này không cần
   App Review.
4. Khi app ở chế độ *Development* chỉ người có vai trò trong app đăng nhập được: thêm người test ở **App roles → Roles**. Chuyển
   sang *Live* khi chạy thật (cần Privacy Policy URL).
5. Điền vào `appsettings.Development.json` (App Secret là bí mật, không đưa lên git; trên server dùng biến môi trường
   `ExternalAuth__Facebook__AppId`, `ExternalAuth__Facebook__AppSecret`):
   `"ExternalAuth": { "Facebook": { "AppId": "<App ID>", "AppSecret": "<App Secret>" } }`.
   App Flutter dùng gói `flutter_facebook_auth`, xin quyền `email`, `public_profile`, gửi `accessToken.tokenString` lên backend.
6. Tự thử không cần app: **Tools → Graph API Explorer**, chọn app RoomMate, *Generate Access Token* với quyền `email` → chép token →
   gửi vào `POST /api/auth/facebook` trên Swagger.

## Thanh toán đẩy tin qua SePay (FR-BOOST, đang thiết lập)

Cấu hình ở mục `SePay` (bí mật để trong `appsettings.Development.json` hoặc biến môi trường `SePay__...`):

| Khóa | Ý nghĩa |
|---|---|
| `WebhookApiKey` | API key tự đặt khi tạo webhook trên dashboard SePay (chứng thực kiểu API Key); SePay gửi header `Authorization: Apikey <key>` |
| `BankCode` | Tên ngân hàng của tài khoản nhận theo SePay, ví dụ `MBBank` |
| `AccountNumber`, `AccountName` | Tài khoản nhận tiền của hệ thống, đã liên kết với SePay |
| `OrderCodePrefix` | Tiền tố mã thanh toán, phải trùng "Cấu trúc mã thanh toán" trên SePay (mặc định `RM`) |
| `OrderExpiryMinutes` | Đơn hết hạn sau 15 phút (BR-93) |

Gói đẩy tin và giá nằm ở mục `BoostPackages` (BR-90). Ở máy dev chưa điền SePay thì API vẫn chạy và in cảnh báo;
ở production thiếu SePay thì API không khởi động.

## Đăng tin (FR-LIST-01 đến FR-LIST-06)

| Endpoint | Việc |
|---|---|
| `GET /api/locations/provinces` | Tỉnh/thành (công khai, lấy từ bảng `wards`) |
| `GET /api/locations/provinces/{code}/wards` | Xã/phường của tỉnh |
| `GET /api/amenities` | Tiện ích chưa bị ẩn |
| `POST/GET /api/landlord/properties`, `GET/PUT/DELETE /api/landlord/properties/{id}` | Dãy trọ (Bearer, vai trò Landlord). `curfewTime` dạng `"HH:mm"` hoặc null; vị trí ghim bằng `latitude`, `longitude` |
| `POST /api/landlord/properties/{id}/rooms` | Tạo phòng = gửi duyệt (Chờ duyệt). 3-15 ảnh `{ publicId, url }` https jpg/png/webp, ảnh đầu là ảnh bìa |
| `GET /api/landlord/rooms?propertyId=&approvalStatus=&status=` | Phòng của tôi, có lọc |
| `GET/PUT/DELETE /api/landlord/rooms/{id}` | Xem, sửa, xóa mềm phòng |
| `PATCH /api/landlord/rooms/{id}/status` | `{ status, availableFrom? }`: Available, AvailableSoon (ngày trống trong 60 ngày tới), Rented, Hidden |
| `POST /api/landlord/rooms/{id}/confirm-available` | Xác nhận phòng vẫn còn trống (BR-15); phòng bị ẩn hiển thị lại |

Quy tắc: chỉ Chủ trọ đã xác minh, có họ tên và số điện thoại mới đăng được (BR-10). Tin Đã duyệt sửa tiêu đề, mô tả,
giá thuê, tiền cọc hoặc ảnh thì về Chờ duyệt; sửa địa chỉ/vị trí dãy trọ đưa mọi phòng Đã duyệt của dãy về Chờ duyệt và
xóa thời gian đi đến trường đã tính; tin Bị từ chối sửa là gửi lại (BR-11, BR-18). Không mở lại hay xóa phòng/dãy đang có
lượt thuê hoạt động (BR-14, BR-17). Mô tả không được chứa số điện thoại hoặc đường link (BR-12).

**Job nền `ListingMaintenanceJob`** (mỗi giờ): phòng Sắp trống đến ngày trống (giờ Việt Nam) chuyển Còn trống; tin Đã duyệt
không cập nhật hoặc xác nhận trong 45 ngày chuyển Ẩn. Chưa có nhắc ở mốc 30 ngày (chờ hệ thống thông báo FR-NOTI).

## Tìm phòng và lưu tin (FR-SRCH-01, 02, 04, 05, 07, 08, 09, 10, FR-FAV-01)

| Endpoint | Việc |
|---|---|
| `GET /api/rooms` | Không cần đăng nhập. Chỉ tin Đã duyệt, Còn trống hoặc Sắp trống, chủ trọ không bị khóa, chưa xóa (BR-20). 20 kết quả mỗi trang |
| `GET /api/rooms/{id}` | Trang chi tiết: ảnh, bảng giá dãy trọ, tiện ích, thời gian đi tới trường, chủ trọ (tên, ngày tham gia, số tin đang đăng, điểm đánh giá). Không có số điện thoại. Khách gửi header `X-Device-Id` để được tính lượt xem |
| `POST /api/rooms/{id}/phone` | Hiện số: chỉ Người thuê đã đăng nhập, mỗi lần bấm ghi vào `room_events` (BR-25) |
| `GET /api/rooms/{id}/cost-estimate?occupants=&electricityKwh=&waterM3=` | Ước tính chi phí tháng theo công thức hóa đơn (BR-56), mặc định 100 kWh; phần mỗi người làm tròn lên 1.000 đ |
| `PUT/DELETE /api/users/me/saved-rooms/{roomId}`, `GET /api/users/me/saved-rooms` | Lưu, bỏ lưu, danh sách tin đã lưu (tối đa 200 - BR-37). Tin ngừng hiển thị vẫn trong danh sách với `isAvailable: false` |
| `GET /api/users/me/viewed-rooms` | 50 phòng xem gần nhất (FR-SRCH-10) |

Tham số tìm kiếm: `q` (tiêu đề, mô tả, tên dãy, địa chỉ, xã, tỉnh; gõ không dấu và gõ dở chữ vẫn ra), `provinceCode`, `wardId`,
`minRent`, `maxRent`, `minArea`, `maxArea`, `roomTypes` (lặp lại được), `amenityIds` (phòng phải có đủ), `occupants`,
`gender` (Male/Female, gồm cả phòng không giới hạn), `noCurfew`, `notSharedWithLandlord`, `allowPets`,
`sort` = `newest` (mặc định, tin đang đẩy đứng trước - BR-92) | `price_asc` | `price_desc` | `rating` (phòng có từ 3 đánh giá
trước - BR-21), `page`.

Lượt xem (BR-26): mỗi người (hoặc mỗi thiết bị với Khách) một lượt mỗi phòng trong 24 giờ, chủ trọ xem tin của mình không tính.
Nước tính theo m³ mà không nhập `waterM3` thì ước tính giả định 4 m³/người (`waterAssumed: true`).
Chia sẻ link (FR-SRCH-11) làm ở app/web, dùng `GET /api/rooms/{id}`.

### Lọc theo trường và bản đồ (FR-SRCH-03, FR-SRCH-06, BR-21 đến BR-24)

| Tham số / endpoint | Việc |
|---|---|
| `campusId` + `radiusKm` (1, 2, 3, 5, 10) | Dãy trọ trong bán kính đường chim bay tới cơ sở trường |
| `campusId` + `maxMinutes` (10, 15, 20, 30) + `travelMode` (walk, bike, motorbike) | Theo thời gian đi (ước tính); dãy trọ chưa có thời gian đi bị bỏ qua (BR-24) |
| `sort=nearest` | Gần cơ sở đã chọn nhất (bắt buộc có `campusId`) |
| `north`, `south`, `east`, `west` | "Tìm trong khu vực này" theo khung bản đồ |
| `GET /api/rooms/map` | Cùng bộ lọc; mỗi dãy trọ là một pin với giá thấp nhất và số phòng, tối đa 500 pin; client tự gom cụm |

Khi lọc theo trường, mỗi thẻ phòng có `campus` (khoảng cách chim bay, số phút đi bộ, xe đạp, xe máy).

Cách tính:
- Khoảng cách đường chim bay (PostGIS) tới mọi cơ sở trường chưa ẩn trong 10 km được ghi vào `property_campus_travel` ngay
  khi tạo hoặc dời dãy trọ, và khi Admin thêm, dời hoặc hiện lại cơ sở trường (BR-23).
- `TravelTimeJob` (mỗi 30 phút) gọi OpenRouteService Matrix: đi bộ `foot-walking`, xe đạp `cycling-regular`, xe máy
  `driving-car` (BR-22), mỗi dãy trọ 3 request. Mỗi request ghi `external_logs` để đếm hạn mức (NFR-12).
- ORS lỗi hoặc hết `OpenRouteService:DailyRequestLimit` (mặc định 500) thì dừng tới 0:00 hôm sau giờ Việt Nam (BR-24).
- Gói Basic miễn phí: Matrix 500 request/ngày, 40 request/phút; mỗi lượt job tính tối đa 13 dãy trọ (39 request).
- Địa chỉ API: `https://api.heigit.org/openrouteservice/` (HeiGIT đã tắt `api.openrouteservice.org` từ 28/9/2026).
- Cần `OpenRouteService:ApiKey` (đăng ký miễn phí ở account.heigit.org → API Key) trong
  `appsettings.Development.json` hoặc biến môi trường `OpenRouteService__ApiKey`. Thiếu key thì chỉ có khoảng cách chim bay.

## Lịch xem phòng (FR-APT-01 đến FR-APT-04, BR-32, BR-33)

| Endpoint | Việc |
|---|---|
| `POST /api/rooms/{roomId}/appointments` | Người thuê đặt lịch `{ scheduledAt, note? }`; lịch bắt đầu ở `Pending` (Chờ xác nhận) |
| `GET /api/users/me/appointments?status=` | Lịch của người thuê, giờ hẹn mới nhất trước |
| `GET /api/landlord/appointments?status=&from=&to=` | Lịch của chủ trọ, giờ hẹn sớm nhất trước; `from`/`to` (tối đa 31 ngày) cho dạng lịch tuần |
| `GET /api/appointments/{id}` | Một lịch (chỉ người thuê hoặc chủ trọ liên quan) |
| `POST /api/appointments/{id}/confirm` | Chủ trọ xác nhận lịch `Pending` trước giờ hẹn |
| `POST /api/appointments/{id}/reject` | Chủ trọ từ chối `{ reason }` |
| `POST /api/appointments/{id}/cancel` | Một trong hai bên hủy lịch `Pending`/`Confirmed` trước giờ hẹn, `{ reason }` |

Quy tắc (BR-32):
- `scheduledAt` phải có múi giờ (`Z` hoặc `+07:00`), cách hiện tại ít nhất 2 giờ, trong 14 ngày tới, trong khung
  7:00–21:00 giờ Việt Nam; giây bị bỏ.
- Chỉ đặt được phòng đang hiển thị công khai.
- Mỗi người thuê có tối đa một lịch `Pending`/`Confirmed` cho mỗi phòng và tối đa 5 lịch `Pending` cùng lúc.

`AppointmentStatusJob` (mỗi 5 phút, BR-33): lịch `Pending` đến giờ hẹn thành `Expired`; lịch `Confirmed` quá giờ hẹn 2 giờ
thành `Completed`. Xác nhận lịch đã quá giờ cũng chuyển ngay sang `Expired`.
Mỗi lần lịch đổi trạng thái đều báo cho bên còn lại; nhắc lịch trước 2 giờ (FR-APT-05) xem mục Thông báo.

## Đánh giá phòng (FR-REV-01 đến FR-REV-03, BR-34, BR-35)

| Endpoint | Việc |
|---|---|
| `GET /api/rooms/{roomId}/reviews?page=` | Không cần đăng nhập: `summary` (điểm trung bình 1 chữ số thập phân, số đánh giá, số đánh giá theo từng mức 1-5 sao) và 20 đánh giá mới nhất mỗi trang |
| `POST /api/rooms/{roomId}/reviews` | `{ rating 1-5, comment 10-1000 ký tự }`; chỉ người có lịch xem phòng Đã diễn ra hoặc đã từng ở phòng (BR-34); mỗi người một đánh giá cho mỗi phòng |
| `PUT /api/reviews/{id}` | Tác giả sửa trong 7 ngày kể từ khi đăng; không tự xóa được (BR-35) |
| `POST /api/reviews/{id}/reply` | Chủ trọ của phòng trả lời một lần `{ reply }` |
| `POST /api/admin/reviews/{id}/hide`, `.../show` | Chỉ Admin ẩn `{ reason }` hoặc hiện lại; ghi `audit_logs` |

Điểm trung bình chỉ tính đánh giá đang hiển thị và được ghi lại vào `rooms.rating_average`, `rooms.rating_count` sau mỗi lần
viết, sửa, ẩn, hiện (dùng cho sắp xếp "đánh giá cao nhất").

## Thông báo (FR-NOTI-01 đến FR-NOTI-03, FR-APT-05, BR-15, BR-38)

Mỗi thông báo đi theo 3 bước: **lưu vào bảng `notifications`** (nội dung tiếng Anh, NFR-16) → **gửi realtime**
qua SignalR tới các kết nối đang mở → **xếp hàng đẩy FCM** (job nền `PushDispatchJob` gửi, request không phải chờ Firebase).

| Endpoint | Việc |
|---|---|
| `GET /api/notifications?before=&limit=` | Trung tâm thông báo, mới nhất trước; tải tiếp bằng `before = nextBefore`; kèm `unreadCount` |
| `GET /api/notifications/unread-count` | Số chưa đọc (badge) |
| `POST /api/notifications/{id}/read`, `POST /api/notifications/read-all` | Đánh dấu đã đọc từng cái hoặc tất cả |
| `PUT /api/users/me/push-token` | `{ refreshToken, fcmToken, platform: Android/Ios/Web }`: gắn token FCM vào **phiên đăng nhập của thiết bị này** |
| `DELETE /api/users/me/push-token` | `{ refreshToken }`: thiết bị thôi nhận đẩy |
| `GET/PUT /api/users/me/notification-settings` | `{ mutedTypes: [...] }`: tắt đẩy theo từng loại; thông báo trong app vẫn lưu (FR-NOTI-03) |

**Realtime:** kết nối SignalR tới `/hubs/realtime` với access token (web gửi qua query `access_token`). Server đẩy sự kiện
`notification` (cùng dạng một phần tử của `GET /api/notifications`). Mọi thao tác ghi vẫn đi qua REST API.

**Đẩy FCM:** mỗi thiết bị nhận riêng (token lưu trên `refresh_tokens`), đăng xuất là thôi nhận; một máy chỉ thuộc phiên đăng
nhập gần nhất; token Firebase báo không còn hợp lệ thì tự bị gỡ. Payload `data` luôn có `type`, `notificationId` và id để mở
đúng màn hình (`appointmentId`, `roomId`, `reviewId`).

Đang báo: lịch xem phòng (yêu cầu mới, xác nhận, từ chối, hủy, hết hạn, đã diễn ra kèm mời đánh giá), kết quả duyệt tin
(duyệt, từ chối kèm lý do, tạm ẩn, mở lại), đánh giá mới và chủ trọ trả lời.
`NotificationJob` (mỗi 5 phút): nhắc lịch xem phòng trước 2 giờ cho cả hai bên (FR-APT-05), nhắc chủ trọ xác nhận còn trống
sau 30 ngày (BR-15, mỗi lần xác nhận nhắc tối đa một lần), xóa thông báo quá 90 ngày (BR-38).
Đổi schema: `database/changes/004_muted_push_types.sql` (thêm cột `users.muted_push_types`).

## Chat (FR-CHAT-01 đến FR-CHAT-04, BR-30, BR-31, BR-36)

| Endpoint | Việc |
|---|---|
| `POST /api/rooms/{roomId}/conversations` | Người thuê mở chat với chủ trọ từ tin phòng; mỗi cặp (người thuê, phòng) một hội thoại (201 mới, 200 đã có); tự đính kèm thẻ phòng (BR-30) |
| `GET /api/conversations` | Danh sách hội thoại, tin mới nhất trước, kèm `unreadCount`, tin cuối, thẻ phòng, người kia |
| `GET /api/conversations/{id}` | Một hội thoại; `otherLastReadMessageId` để hiện "Đã xem" |
| `GET /api/conversations/{id}/messages?before=&limit=` | Tin nhắn mới nhất trước, tải tiếp bằng `before = nextBefore` |
| `POST /api/conversations/{id}/messages` | `{ content?, imageUrls? }`: chữ tối đa 2.000 ký tự, tối đa 5 ảnh https JPG/PNG/WEBP (BR-31) |
| `POST /api/conversations/{id}/read` | `{ lastMessageId }`: đã xem tới tin này (không lùi mốc) |
| `POST/DELETE /api/users/{userId}/block`, `GET /api/users/me/blocks` | Chặn, bỏ chặn: người bị chặn không gửi được tin cho người chặn (BR-31) |
| `POST /api/reports` | `{ targetType: Room/User/Review/Message/Conversation, targetId, reason, description? }`; chỉ báo cáo được tin phòng, đánh giá đang hiển thị của người khác, hội thoại và tin nhắn mình tham gia; mỗi người một báo cáo đang mở cho cùng đối tượng; tin phòng có 5 người báo cáo thì tự Tạm ẩn và báo chủ trọ (BR-36) |

**Realtime** (SignalR `/hubs/realtime`): sự kiện `message` tới cả hai bên khi có tin mới, `read` tới bên kia khi một bên xem.
**Thông báo đẩy** (FR-CHAT-03): chỉ khi người nhận không có kết nối realtime nào (app đang đóng); tin chat không lưu vào
trung tâm thông báo vì đã có danh sách hội thoại. Admin và Staff xử lý báo cáo ở trang quản trị (mục dưới).
**Chat nhóm của phòng** (FR-TEN-06): mỗi lượt thuê có một hội thoại `Household` dùng chung các endpoint trên, gồm các thành viên
có tài khoản đang ở (không có chủ trọ); `otherUser` null, `household` có tên phòng và thành viên. Rời phòng thì không đọc được nữa.

## Lượt thuê (FR-TEN-01 đến FR-TEN-07, BR-50 đến BR-54, BR-59)

Lượt thuê là khoảng thời gian một nhóm người ở một phòng. Người quản lý lượt thuê là chủ trọ của phòng hoặc người đại diện
(một thành viên có tài khoản). Phòng tự quản là lượt thuê người thuê tự tạo khi chủ trọ không dùng app (không gắn tin phòng).

| Endpoint | Việc |
|---|---|
| `POST /api/landlord/rooms/{roomId}/tenancy` | Chủ trọ: `{ startDate, billingDay 1-28, electricityReading, waterReading?, monthlyRent?, deposit?, paymentDueDays? 1-15, members?: [{ fullName, phone?, email? }] }`. Tiền thuê, cọc bỏ trống thì lấy từ phòng; chỉ số nước bắt buộc khi tính nước theo m³. Phòng chuyển Đã cho thuê; mỗi phòng một lượt thuê đang hoạt động (409 `ROOM_HAS_TENANCY`) |
| `GET /api/landlord/tenancies?propertyId=` | Chủ trọ: lượt thuê đang hoạt động theo dãy trọ, kèm người đại diện và hóa đơn kỳ gần nhất |
| `POST /api/tenancies` | Người thuê tạo phòng tự quản `{ displayName, addressText?, startDate, monthlyRent, deposit?, billingDay }`, tối đa 10 người |
| `GET /api/users/me/tenancy` | "Phòng của tôi": phòng, chủ trọ, thành viên, 6 hóa đơn gần nhất, id chat nhóm (404 `NO_ACTIVE_TENANCY` nếu chưa ở đâu) |
| `GET /api/tenancies/{id}` | Xem lượt thuê (chủ trọ hoặc thành viên, kể cả đã rời) |
| `POST /api/tenancies/{id}/invitations` | `{ email }` hoặc `{ phone }`; thêm `memberId` để mời người đó gộp tài khoản vào thành viên tạm. Người có tài khoản nhận thông báo |
| `POST /api/tenancies/{id}/members` | Thành viên tạm chưa có tài khoản `{ fullName, phone? }` |
| `POST /api/tenancies/{id}/invite-code` | Tạo mã mời mới 6 ký tự, hiệu lực 48 giờ (mã chỉ hiện cho người quản lý) |
| `GET /api/users/me/tenancy-invitations` | Lời mời đang chờ mình (theo tài khoản, email, số điện thoại) |
| `POST /api/tenancy-invitations/{memberId}/accept`, `.../decline` | Chấp nhận hoặc từ chối |
| `POST /api/tenancies/join` | Vào phòng bằng `{ code }` |
| `PUT /api/tenancies/{id}/representative` | `{ memberId }`: đổi người đại diện (phải là thành viên có tài khoản đang ở) |
| `POST /api/tenancies/{id}/members/{memberId}/leave` | `{ leftOn? }`: tự rời, người quản lý cho rời hoặc hủy lời mời. Người đại diện phải chuyển quyền trước khi rời |
| `POST /api/tenancies/{id}/end` | `{ endDate? }`: chủ trọ kết thúc lượt thuê của phòng, người đại diện kết thúc phòng tự quản. Mọi thành viên rời phòng, phòng chuyển Còn trống, dữ liệu vẫn xem được |

Quy tắc: số người đang ở không vượt số người ở tối đa của phòng (lời mời đang chờ cũng giữ chỗ); một người chỉ đang ở một lượt
thuê (409 `ALREADY_IN_TENANCY`); người có tài khoản vào đầu tiên tự làm người đại diện nếu chưa có ai; chỉ số điện nước đầu kỳ lưu
khi tạo lượt thuê. Không tự gộp thành viên tạm theo số điện thoại vì số điện thoại chưa được xác minh (BR-51).

Chưa làm: kiểm tra số dư chia tiền trước khi rời phòng (BR-67) và chi tiêu chung ở "Phòng của tôi", làm cùng FR-SPL.

## Hóa đơn hàng tháng (FR-INV-01 đến FR-INV-09, BR-52 đến BR-59)

Kỳ hóa đơn ghi `"YYYY-MM"`. Lượt thuê của phòng: chủ trọ lập, gửi, hủy hóa đơn và xác nhận thanh toán. Phòng tự quản: người đại
diện lập hóa đơn bằng các dòng nhập tay và tự ghi nhận đã thanh toán, không có VietQR (BR-59).

| Endpoint | Việc |
|---|---|
| `GET /api/tenancies/{id}/meter-readings` | Chỉ số các kỳ, mới nhất trước, kèm `electricityUsage`, `waterUsage` (biểu đồ FR-INV-08) |
| `POST /api/tenancies/{id}/meter-readings` | `{ period, electricityReading, waterReading?, electricityReplaced?: { oldFinal, newStart }, waterReplaced?, photoUrl?, confirmHighUsage? }`. Chủ trọ nhập là đã xác nhận; người đại diện phải kèm ảnh, chờ chủ trọ xác nhận |
| `POST /api/tenancies/{id}/meter-readings/{readingId}/confirm` | Chủ trọ xác nhận chỉ số người thuê gửi |
| `GET /api/tenancies/{id}/invoices` | Lịch sử hóa đơn (người thuê không thấy bản nháp) |
| `POST /api/tenancies/{id}/invoices` | "Lập hóa đơn" `{ period }`: bản nháp theo chỉ số đã xác nhận và bảng giá của dãy trọ |
| `GET /api/invoices/{id}` | Từng dòng (số cũ, số mới, đơn giá, thành tiền), các khoản thanh toán, `vietQr` (ảnh QR, số tiền còn lại, nội dung) |
| `PUT /api/invoices/{id}` | Sửa bản nháp `{ rentAmount?, note?, items: [{ type: Other|Discount, description, amount }] }`; `items` thay mọi dòng nhập tay |
| `POST /api/invoices/{id}/send` | Gửi: hạn trả = hôm nay + `paymentDueDays` của lượt thuê; báo cho các thành viên. Phải có tài khoản nhận tiền (409 `PAYOUT_ACCOUNT_REQUIRED`) |
| `POST /api/invoices/{id}/cancel` | Hủy bản nháp, hoặc hóa đơn đã gửi khi chưa có khoản nào được xác nhận (BR-57) |
| `POST /api/invoices/{id}/payments` | Thành viên báo "Tôi đã chuyển khoản" `{ amount?, proofImageUrl? }`, chờ chủ trọ xác nhận |
| `POST /api/invoices/{id}/payments/{paymentId}/confirm` | Chủ trọ xác nhận `{ amount? }` (số thực nhận, xác nhận một phần được) |
| `POST /api/invoices/{id}/payments/{paymentId}/reject` | Chủ trọ báo chưa nhận được |
| `POST /api/invoices/{id}/payments/cash` | Ghi nhận tiền mặt `{ amount? }` (mặc định số còn lại); phòng tự quản dùng để đánh dấu đã trả |
| `GET /api/landlord/income?year=` | Chủ trọ: tổng tiền hóa đơn và tiền đã thu theo từng tháng, danh sách hóa đơn còn nợ |

Quy tắc:

- Chỉ số mới không nhỏ hơn kỳ trước, trừ khi thay đồng hồ (nhập chỉ số cuối đồng hồ cũ và khởi điểm đồng hồ mới). Tiêu thụ hơn 3 lần
  trung bình 3 kỳ gần nhất trả 409 `HIGH_USAGE_CONFIRMATION_REQUIRED`: hỏi lại người dùng rồi gửi lại với `confirmHighUsage = true` (BR-54).
- Dòng hóa đơn theo bảng 12.6a: tiền phòng, điện, nước (theo m³, theo người hoặc khoán), internet, rác, gửi xe (theo phòng hoặc theo
  người); "số người" là số thành viên chưa rời phòng tại ngày chốt. Đơn giá chép vào từng dòng lúc lập (BR-52).
- Mỗi kỳ một hóa đơn, không tính hóa đơn đã hủy (BR-55). Đã có hóa đơn thì không sửa chỉ số kỳ đó; hủy rồi lập lại.
- Nội dung chuyển khoản VietQR: mã phòng (chữ không dấu) + `T` + tháng năm, ví dụ `P1014F2A T112026`.
- Job mỗi giờ: tới ngày chốt mà đã có chỉ số được xác nhận thì tự lập bản nháp (đã hủy thì không tự lập lại); quá hạn chưa trả đủ
  thì chuyển Quá hạn; nhắc trước hạn 1 ngày, đúng ngày hạn và mỗi 3 ngày khi quá hạn, mỗi hóa đơn tối đa một lần mỗi ngày.

Chưa làm: xuất hóa đơn thành ảnh (FR-INV-10, làm ở app); AI đọc số đồng hồ (FR-AI-02).

## Chia tiền trong phòng (FR-SPL-01 đến FR-SPL-07, BR-60 đến BR-67)

Chỉ thành viên có tài khoản của lượt thuê (đang ở hoặc đã rời) dùng được. Người trả và người tham gia là thành viên bất kỳ của lượt
thuê, kể cả thành viên tạm chưa có tài khoản. Mọi số tiền là số nguyên VNĐ.

| Endpoint | Việc |
|---|---|
| `GET /api/tenancies/{id}/expenses?kind=&page=` | Chi tiêu và trả nợ, mới nhất trước; `kind` = `Expense` hoặc `Settlement` |
| `POST /api/tenancies/{id}/expenses` | `{ title, amount ≥ 1.000, paidByMemberId, expenseDate?, category: Groceries|Utilities|Household|Other, splitType, participants: [{ memberId, value? }], receiptUrl?, note? }` |
| `GET/PUT/DELETE /api/expenses/{id}` | Xem; người tạo sửa hoặc xóa (chi tiêu chia hóa đơn chỉ đổi cách chia, không xóa); người trả hủy khoản trả nợ chưa xác nhận |
| `GET /api/expenses/{id}/history` | Lịch sử sửa, xóa: ai, lúc nào, giá trị cũ và mới (BR-66) |
| `POST /api/invoices/{id}/split` | "Chia cho cả phòng" `{ paidByMemberId?, splitType?, participants? }`: mặc định chia đều cho người đang ở tại ngày chốt; người trả mặc định là người duy nhất đã trả chủ trọ. Mỗi hóa đơn chia một lần; hủy hóa đơn thì khoản chia cũng bị hủy (BR-63) |
| `GET /api/tenancies/{id}/balances` | Số dư từng người, gợi ý "A chuyển cho B X đồng" (kèm VietQR nếu người nhận có tài khoản nhận tiền), khoản trả nợ chờ xác nhận |
| `POST /api/tenancies/{id}/balances/remind` | Người được nợ nhắc `{ memberId }` đang nợ mình |
| `POST /api/tenancies/{id}/settlements` | Mình đã trả `{ toMemberId, amount, date?, note? }`, chờ người nhận xác nhận |
| `POST /api/settlements/{id}/confirm`, `.../reject` | Người nhận xác nhận hoặc báo chưa nhận; người nhận chưa có tài khoản thì người đại diện xác nhận thay |
| `POST /api/settlements/{id}/remind` | Người trả nhắc xác nhận sau 7 ngày chờ, mỗi ngày tối đa một lần |
| `GET /api/tenancies/{id}/expenses/stats?year=` | Tổng chi tiêu theo tháng, theo danh mục và phần của mình |

Cách tính:

- 4 cách chia (`splitType`): `Equal` chia đều; `Exact` theo số tiền (`value` là số tiền, tổng phải bằng số tiền chi); `Percentage`
  (`value` là phần trăm, tối đa 2 chữ số thập phân, tổng đúng 100); `ByDays` (`value` là số ngày ở, phần = số tiền × ngày / tổng ngày).
- Mỗi phần làm tròn xuống 1.000 đ; phần lẻ còn lại cộng vào người trả nếu người trả có tham gia, không thì vào người đầu tiên trong
  danh sách. Tổng các phần luôn đúng bằng số tiền chi. Ví dụ 100.000 đ chia đều 3 người, A trả: A 34.000 đ, hai người kia 33.000 đ.
- Số dư = tổng đã trả − tổng phần phải chịu, tính cả khoản trả nợ đã xác nhận (người trả +, người nhận −); dương là được nợ, âm là
  đang nợ; không lưu thành cột mà luôn tính từ dữ liệu. Gợi ý chuyển khoản ghép người nợ nhiều nhất với người được nợ nhiều nhất cho
  tới khi mọi số dư bằng 0 (không quá số người − 1 lần chuyển).
- Thành viên còn số dư khác 0 không rời phòng được (409 `BALANCE_NOT_SETTLED`); người đại diện cho rời bằng
  `POST /api/tenancies/{id}/members/{memberId}/leave` với `{ allowUnsettledBalance: true }` (BR-67). Người đã rời vẫn xem số dư và trả nợ.

## Ngôn ngữ của dữ liệu

Hệ thống chỉ dùng **tiếng Anh**: dữ liệu hệ thống lưu tiếng Anh (giá trị trạng thái, loại, mã lỗi, mô tả dòng hóa đơn, tên tiện ích,
tiêu đề và nội dung thông báo, email OTP) và không có cột song ngữ. Người dùng cần tiếng Việt thì dùng tính năng dịch của trình
duyệt hoặc điện thoại. Tên địa danh, tên trường, tên phòng và nội dung người dùng tự nhập (tin đăng, đánh giá, chat) giữ nguyên như
khi nhập.

## Admin duyệt tin và danh mục (FR-ADM-01, 03, 04, 07)

Duyệt tin dành cho Admin và Staff; danh mục chỉ Admin (xem bảng phân quyền ở mục dưới). Đăng nhập bằng `POST /api/auth/login`.
Mỗi thao tác ghi `audit_logs` (ai, lúc nào, đối tượng, lý do) cùng lần lưu với thay đổi (BR-81).

| Endpoint | Việc |
|---|---|
| `GET /api/admin/rooms/pending?page=` | Hàng chờ duyệt, gửi duyệt sớm nhất lên đầu, 20 tin mỗi trang; mỗi tin kèm dãy trọ, chủ trọ và `changes` (FR-ADM-04) |
| `GET /api/admin/rooms/{id}` | Xem một tin như người dùng thấy, kèm các trường đã đổi so với bản đã duyệt gần nhất |
| `POST /api/admin/rooms/{id}/approve` | `{ updatedAt }` là `room.updatedAt` Admin đã xem; chủ trọ sửa sau đó thì 409 `ROOM_CHANGED`. Lưu bản đã duyệt vào `approved_snapshot` |
| `POST /api/admin/rooms/{id}/reject` | `{ updatedAt, reasons: [...], note? }`, ít nhất một lý do: WrongPhotos, WrongInformation, Violation, Duplicate, Other (BR-18) |
| `POST /api/admin/rooms/{id}/suspend` | `{ reason }` tạm ẩn tin đã duyệt (BR-80) |
| `POST /api/admin/rooms/{id}/reopen` | Mở lại; nếu chủ trọ đã sửa trường quan trọng lúc bị ẩn thì tin về Chờ duyệt |
| `GET/POST /api/admin/amenities`, `PUT /api/admin/amenities/{id}` | Tiện ích (mã không đổi được sau khi tạo) |
| `GET/POST /api/admin/campuses`, `PUT /api/admin/campuses/{id}` | Trường và cơ sở trường, ghim vị trí trong Việt Nam |
| `PATCH .../amenities/{id}/visibility`, `PATCH .../campuses/{id}/visibility` | `{ isHidden }`: chỉ ẩn hoặc hiện lại, không xóa (BR-83) |
| `POST /api/admin/campuses/import` | Multipart, trường `file`, CSV UTF-8 tối đa 1 MB. Tiêu đề `school_name,school_short_name,campus_name,address,ward_code,latitude,longitude`. Trùng tên trường + tên cơ sở thì cập nhật; một dòng sai là không import gì |
| `GET /api/campuses?q=` | Công khai: cơ sở trường chưa ẩn, gõ không dấu vẫn tìm được |

Chưa làm: tính lại thời gian đi khi thêm hoặc dời cơ sở trường (BR-23) và thông báo kết quả duyệt cho chủ trọ (làm cùng FR-NOTI).

## Trang quản trị: Admin và Staff (FR-ADM-02, 05, 06, 08, 09)

Vai trò **Staff** (nhân viên chăm sóc khách hàng) đỡ việc cho Admin: duyệt tin, xử lý báo cáo, khóa người dùng vi phạm. Staff không
tự đăng ký được; Admin tạo bằng `POST /api/admin/staff`. Mọi thao tác của Admin và Staff ghi `audit_logs` kèm người làm (BR-81).

| Chức năng | Admin | Staff |
|---|---|---|
| Dashboard | Có | Có |
| Duyệt, từ chối, tạm ẩn, mở lại tin; ẩn/hiện đánh giá | Có | Có |
| Xử lý báo cáo vi phạm | Có | Có |
| Tìm, xem người dùng; khóa, mở khóa Người thuê và Chủ trọ | Có | Có |
| Khóa, mở khóa Staff; tạo Staff | Có | Không |
| Danh mục tiện ích, trường; đồng bộ xã/phường | Có | Không |
| Nhật ký thao tác, tình trạng job nền | Có | Không |

Không ai khóa được tài khoản Admin hay tự khóa mình qua API (403 `USER_PROTECTED`). Staff bị khóa mất quyền ngay, không đợi access token hết hạn.

| Endpoint | Việc |
|---|---|
| `GET /api/admin/dashboard` | Người dùng theo vai trò, mới trong 7 và 30 ngày; tin theo trạng thái duyệt và trạng thái phòng, số tin chờ duyệt; số báo cáo đang mở; lượt gọi Gemini, OpenRouteService, email hôm nay (giờ Việt Nam) so với hạn mức, `warning` khi từ 80% (NFR-12) |
| `GET /api/admin/users?q=&role=&status=&page=` | Tìm theo tên (gõ không dấu được), email hoặc số điện thoại, 20 người mỗi trang |
| `GET /api/admin/users/{id}` | Hồ sơ, tin đăng (chủ trọ), số báo cáo đang mở nhắm vào người này |
| `POST /api/admin/users/{id}/lock` | `{ reason }` bắt buộc (BR-82): người bị khóa nhận thông báo đẩy và thấy lý do khi đăng nhập, không đăng nhập hay làm mới phiên được nữa, tin của chủ trọ ngừng hiển thị (BR-07) |
| `POST /api/admin/users/{id}/unlock` | Mở khóa |
| `POST /api/admin/staff` | Chỉ Admin: `{ email, fullName, password, phone? }` tạo tài khoản Staff đã xác minh; Staff tự đổi mật khẩu sau khi đăng nhập |
| `GET /api/admin/reports?targetType=&page=` | Đối tượng có báo cáo đang mở, nhiều lượt báo cáo lên đầu; mỗi dòng kèm tóm tắt nội dung, người đăng, số lượt theo lý do |
| `GET /api/admin/reports/{targetType}/{targetId}` | Đối tượng và mọi báo cáo về nó (cả đã xử lý) |
| `POST /api/admin/reports/{targetType}/{targetId}/resolve` | `{ action, note }` đóng mọi báo cáo đang mở của đối tượng. `None`: bỏ qua (tin bị hệ thống tự ẩn thì mở lại). `HideContent`: tạm ẩn tin phòng, ẩn đánh giá hoặc tin nhắn. `LockUser`: khóa người đăng. `note` bắt buộc khi ẩn hoặc khóa, dùng làm lý do gửi người bị xử lý |
| `GET /api/admin/audit-logs?actorId=&action=&targetType=&targetId=&from=&to=&page=` | Chỉ Admin: nhật ký, mới nhất trước, 50 dòng mỗi trang |
| `GET /api/admin/jobs` | Chỉ Admin: lần chạy gần nhất, kết quả, lỗi, số lượt chạy và lỗi của từng job nền kể từ khi API khởi động |

Hành động hợp lệ theo loại: tin phòng, đánh giá, tin nhắn có cả 3; người dùng có `None` và `LockUser`; hội thoại chỉ `None` (đọc rồi
xử lý tin nhắn hoặc người dùng cụ thể). Hạn mức email đặt ở `SmtpSettings:DailySendLimit` (mặc định 500).

Chưa làm: báo cáo hồ sơ ở ghép (làm cùng FR-RM); gửi thông báo cho Admin khi hạn mức đạt 80% (hiện chỉ hiện trên dashboard).

## Danh mục tỉnh/thành, xã/phường tự đồng bộ

`WardSyncJob` (BackgroundService) chạy khi API khởi động và mỗi 24 giờ (`WardSync:IntervalHours`), cập nhật bảng `wards`
theo mã đơn vị hành chính của Nhà nước. Khi có nghị quyết sáp nhập, đổi tên hay lên phường, app và web tự có danh mục mới,
không cần sửa code hay API.

- **Nguồn chính:** [ThangLeQuoc/vietnamese-provinces-database](https://github.com/ThangLeQuoc/vietnamese-provinces-database)
  (MIT), cập nhật theo từng nghị quyết. **Nguồn phụ:** [provinces.open-api.vn](https://provinces.open-api.vn/api/v2/), dùng để
  tra xã cũ sang xã mới khi sáp nhập và để đối chiếu chéo mỗi lần đồng bộ (chỗ lệch ghi vào log, không ghi đè nguồn chính).
- **Không bao giờ xóa dòng:** xã/phường không còn trong danh mục được đánh dấu `retired_at` và trỏ tới xã/phường tiếp nhận
  (`replaced_by_id`). Xã tiếp nhận chỉ được nhận khi đối chiếu hai chiều khớp cả mã lẫn tên. Dãy trọ cũ vẫn hiển thị;
  `wardIsRetired` trong dãy trọ báo chủ trọ chọn lại xã/phường. Xã/phường đã ngừng không còn trong danh sách chọn mới.
- **Chặn dữ liệu sai:** cả lần đồng bộ bị bỏ (danh mục cũ giữ nguyên) nếu nguồn có mã trùng, loại đơn vị lạ, xã thuộc tỉnh
  không có, ít hơn `MinWards` xã, hoặc làm mất hơn `MaxUnresolvedRetirePercent`% xã mà không có bảng chuyển đổi.
- Tên chuẩn hóa dấu thanh kiểu mới như văn bản hành chính (Hoà -> Hòa, Thuỷ -> Thủy).
- `GET /api/locations/wards/{id}`: một xã/phường kể cả đã ngừng, kèm `currentWard` là xã/phường hiện hành đã tiếp nhận nó.
- `POST /api/admin/locations/sync` (Admin): đồng bộ ngay, trả số đã thêm, sửa, ngừng. Lỗi nguồn trả 503
  `WARD_SOURCE_UNAVAILABLE`, dữ liệu không qua kiểm tra trả 502 `WARD_SYNC_REJECTED`.
- Nguồn đổi địa chỉ hoặc ra phiên bản mới (ví dụ `/api/v3/`) thì chỉ sửa `WardSync:DatasetUrl`, `WardSync:OpenApiBaseUrl`.

Đối chiếu ngày 28/11/2026: 34 tỉnh/thành (9 thành phố trực thuộc trung ương), 3.321 xã/phường; Bắc Ninh 45 phường, 54 xã
(NQ 388/NQ-UBTVQH16), Đồng Nai 33 phường, 62 xã (NQ 237/NQ-UBTVQH16). provinces.open-api.vn lúc đó chưa có 22 phường mới này.


## Gemini (FR-AI)

Điền `Gemini:ApiKey` trong `appsettings.Development.json` (không commit) hoặc biến môi trường `Gemini__ApiKey`; lấy key ở
Google AI Studio → Get API key. Model mặc định `gemini-3.5-flash-lite` (khoảng 1 giây), dự phòng `gemini-3.1-flash-lite` khi model chính quá tải hoặc hết
hạn mức; `gemini-3.5-flash` từng mất 23-36 giây lúc cao điểm nên không dùng làm mặc định.
Timeout 10 giây (BR-73) và hạn mức lượt mỗi ngày (BR-70) nằm ở mục `Gemini` trong `appsettings.json`.
`ProviderDailyRequestLimit` (mặc định 1000) cần so lại với hạn mức thật của gói miễn phí trên AI Studio. Thiếu key thì API vẫn
chạy và in cảnh báo. Hiện mới có cấu hình (`GeminiSettings`); các tính năng AI chưa làm.

## Firebase Cloud Messaging (thông báo đẩy, FR-NOTI-02)

Dùng gói **Spark** (miễn phí, không cần thẻ). Khóa service account lấy ở Firebase Console → Settings → Service accounts →
Generate new private key. Máy dev: đặt `Firebase:CredentialPath` trong `appsettings.Development.json` trỏ tới file `.json`
nằm **ngoài repo**. Khi deploy: đặt cả nội dung file vào biến môi trường `Firebase__CredentialJson`. Không commit file khóa
(`.gitignore` đã chặn `*firebase-adminsdk*.json`). Thiếu cấu hình thì API vẫn chạy, chỉ không đẩy được thông báo.
Hiện mới khởi tạo Firebase Admin SDK lúc khởi động; gửi thông báo sẽ làm cùng FR-NOTI.

## Cloudinary (ảnh, NFR-09)

Điền vào `appsettings.Development.json` (không commit) hoặc biến môi trường `Cloudinary__CloudName`, `Cloudinary__ApiKey`,
`Cloudinary__ApiSecret`. Lấy ở Cloudinary Console → Settings → API Keys. `ApiSecret` là bí mật: không commit, không gửi cho
client. `Cloudinary:UploadFolder` (mặc định `roommate`) là thư mục gốc; `MaxImageBytes` = 5 MB mỗi ảnh (BR-12).
Hiện mới có cấu hình (`CloudinarySettings`); API ký upload cho client chưa làm.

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
