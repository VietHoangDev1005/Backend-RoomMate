# Giải thích các bảng trong database RoomMate

Tài liệu đọc kèm [schema.sql](schema.sql). Nếu hai bên lệch nhau thì `schema.sql` là chuẩn.

## Quy ước chung (áp dụng cho mọi bảng)

| Thứ | Ý nghĩa |
|---|---|
| `id uuid DEFAULT uuidv7()` | Khóa chính. UUID v7 tăng dần theo thời gian nên chèn vào index nhanh và sắp theo id ≈ sắp theo thời điểm tạo. |
| `id bigint IDENTITY` | Dùng cho bảng ghi rất nhiều dòng và cần thứ tự tuyệt đối: `messages`, `room_events`, `external_logs`. |
| `id integer IDENTITY` | Danh mục nhỏ: `wards`, `amenities`. |
| `created_at` | Thời điểm tạo dòng (UTC). |
| `updated_at` | Thời điểm sửa gần nhất, trigger `set_updated_at` tự gán, code không cần set. |
| `deleted_at` | Xóa mềm: khác null = đã xóa, dòng vẫn còn. Chỉ có ở `users`, `properties`, `rooms`, `shared_expenses` (và `messages`). |
| Tiền | `bigint`, đơn vị VNĐ, không có số lẻ. |
| "Enum" | Lưu chuỗi `varchar`, giá trị hợp lệ nằm trong `CHECK` **và** trong `RoomMate.Domain/Enums`. Thêm giá trị mới phải sửa cả hai. |
| `location geography(point, 4326)` | Tọa độ GPS (PostGIS). X = kinh độ, Y = vĩ độ. |
| `citext` | Chuỗi không phân biệt hoa thường (dùng cho email). |
| OTP | Không có bảng. OTP, số lần gửi, mốc khóa nằm trên Redis. |

Toàn bộ: **30 bảng, 8 nhóm**.

---

## 1. Địa giới và trường

### `wards` — Xã/phường/đặc khu
Danh mục địa giới hành chính 2 cấp (sau 01/07/2025), import từ CSV. Tỉnh không có bảng riêng mà nằm luôn trong từng dòng xã/phường.

| Trường | Ý nghĩa |
|---|---|
| `id` | Khóa chính số. |
| `code` | Mã xã/phường chính thức, duy nhất. |
| `name` | Tên xã/phường. |
| `kind` | `Ward` (phường), `Commune` (xã), `SpecialZone` (đặc khu). |
| `province_code` | Mã tỉnh/thành chứa xã này. Có index để lọc theo tỉnh. |
| `province_name` | Tên tỉnh/thành. |
| `province_kind` | `City` (thành phố trực thuộc TW) hoặc `Province` (tỉnh). |

### `campuses` — Cơ sở trường
Mỗi dòng là một cơ sở của một trường (một trường có nhiều cơ sở thì nhiều dòng). Dùng để tính khoảng cách phòng → trường và để người dùng chọn trường của mình.

| Trường | Ý nghĩa |
|---|---|
| `school_name` | Tên đầy đủ của trường. |
| `school_short_name` | Tên viết tắt (VD: "HCMUS"). |
| `school_logo_url` | Link logo. |
| `name` | Tên cơ sở (VD: "Cơ sở Linh Trung"). |
| `address` | Địa chỉ dạng chữ. |
| `ward_id` | Thuộc xã/phường nào → `wards`. |
| `location` | Tọa độ cơ sở. Có index GiST để tìm theo bán kính. |
| `is_hidden` | Ẩn khỏi danh sách chọn. Danh mục đang được dùng thì chỉ ẩn, không xóa (BR-83). |

Có thêm index trigram trên tên trường (bỏ dấu, chữ thường) để AI tìm "gần đúng" tên trường người dùng gõ.

### `amenities` — Tiện ích
Danh mục tiện ích của phòng (máy lạnh, WC riêng, wifi…). Có 16 dòng khởi tạo ở cuối `schema.sql`.

| Trường | Ý nghĩa |
|---|---|
| `id` | Khóa chính số; `rooms.amenity_ids` chứa các id này. |
| `code` | Mã máy đọc, duy nhất (VD: `air_conditioner`). |
| `name` | Tên hiển thị (tiếng Anh). |
| `icon` | Tên icon phía app dùng. |
| `sort_order` | Thứ tự hiển thị. |
| `is_hidden` | Ẩn khỏi danh sách chọn. Không xóa vì `rooms` đang trỏ tới (không có khóa ngoại). |

---

## 2. Tài khoản

### `users` — Tài khoản
Một bảng cho cả 3 vai trò: người thuê, chủ trọ, admin.

| Trường | Ý nghĩa |
|---|---|
| `role` | `Tenant` (người thuê), `Landlord` (chủ trọ), `Staff` (nhân viên CSKH, do Admin tạo), `Admin`. |
| `email` | Email đăng nhập, không phân biệt hoa thường, duy nhất trong các tài khoản chưa xóa. Xóa tài khoản xong 24 giờ sau mới đăng ký lại được email đó (kiểm tra ở service). |
| `phone` | SĐT di động VN dạng `+84xxxxxxxxx`. Chủ trọ bắt buộc có (BR-02). Không xác minh OTP. Duy nhất nếu có. |
| `password_hash` | Mật khẩu đã băm. Không bao giờ lưu mật khẩu gốc. |
| `full_name` | Họ tên. |
| `avatar_url` | Ảnh đại diện. |
| `gender` | `Male`, `Female`, `Other`; có thể để trống. Dùng cho lọc phòng giới hạn giới tính và ở ghép. |
| `date_of_birth` | Ngày sinh. |
| `campus_id` | Trường người dùng đang học → `campuses`. Trường bị xóa thì tự thành null. |
| `bank_bin` | Mã BIN ngân hàng (dùng sinh VietQR). |
| `bank_name` | Tên ngân hàng. |
| `bank_account_number` | Số tài khoản nhận tiền. |
| `bank_account_name` | Tên chủ tài khoản. 4 trường ngân hàng phải **có đủ cả 4 hoặc trống cả 4**. |
| `terms_accepted_at` | Lúc đồng ý điều khoản (bắt buộc khi đăng ký). |
| `is_verified` | `false` cho đến khi nhập đúng OTP đăng ký. Chưa xác minh quá 12 giờ thì job xóa hẳn (BR-09). |
| `verified_at` | Lúc xác minh xong. |
| `status` | `Active` hoặc `Locked` (Admin khóa). |
| `lock_reason` | Lý do khóa; bắt buộc khi `Locked` (BR-82). |
| `locked_at` | Lúc bị khóa. |
| `failed_login_count` | Số lần đăng nhập sai liên tiếp. Đủ 5 lần thì khóa đăng nhập 15 phút (BR-05). |
| `login_locked_until` | Khóa đăng nhập tạm đến thời điểm này (khác với `status = Locked` là khóa vĩnh viễn bởi Admin). |
| `last_login_at` | Lần đăng nhập gần nhất. |
| `deleted_at` | Xóa mềm. |

### `refresh_tokens` — Phiên đăng nhập trên từng thiết bị
Mỗi dòng là một refresh token (sống 30 ngày). Mỗi lần dùng để lấy access token mới thì token cũ bị thu hồi và sinh dòng mới (xoay vòng, BR-06).

| Trường | Ý nghĩa |
|---|---|
| `user_id` | Của ai → `users`. Xóa user thì xóa theo. |
| `token_hash` | Hash của token (không lưu token gốc). Duy nhất. |
| `expires_at` | Hết hạn lúc nào. |
| `revoked_at` | Thu hồi lúc nào (đăng xuất hoặc đã xoay vòng). Null = còn dùng được. |
| `replaced_by_token_id` | Token mới thay thế token này; dùng để phát hiện token cũ bị dùng lại (dấu hiệu bị đánh cắp). |
| `device_info` | Mô tả thiết bị (tên máy, trình duyệt). |
| `created_by_ip` | IP lúc tạo token. |
| `fcm_token` | Token Firebase để gửi thông báo đẩy tới thiết bị này. Khi xoay vòng phải chép sang dòng mới. |
| `platform` | `Android`, `Ios`, `Web`. |

---

## 3. Dãy trọ và phòng

### `properties` — Dãy trọ
Một chủ trọ có nhiều dãy trọ; một dãy có nhiều phòng. Thông tin chung cho mọi phòng (địa chỉ, giá điện nước…) để ở đây để không phải nhập lại từng phòng.

| Trường | Ý nghĩa |
|---|---|
| `landlord_id` | Chủ trọ → `users`. |
| `name` | Tên dãy trọ. |
| `address_line` | Số nhà, đường. |
| `ward_id` | Xã/phường → `wards`. |
| `location` | Tọa độ; bắt buộc nằm trong khung lãnh thổ VN (BR-13). |
| `electricity_price` | Giá điện mỗi kWh (0–10.000 đ). |
| `water_price` | Giá nước. |
| `water_billing_type` | Cách tính nước: `PerCubicMeter` (theo khối), `PerPerson` (theo người), `FixedPerRoom` (cố định/phòng). |
| `internet_fee` + `internet_billing_type` | Phí internet, tính `PerRoom` hoặc `PerPerson`. |
| `trash_fee` + `trash_billing_type` | Phí rác, tương tự. |
| `parking_fee` + `parking_billing_type` | Phí giữ xe, tương tự. |
| `curfew_time` | Giờ đóng cửa; null = tự do. |
| `shared_with_landlord` | Ở chung với chủ. |
| `allow_pets` | Cho nuôi thú cưng. |
| `travel_times_computed_at` | Lúc tính xong thời gian đi đến các trường (bảng `property_campus_travel`). Null = chưa tính, app tạm hiển thị khoảng cách chim bay. |
| `deleted_at` | Xóa mềm. |

Có index tìm kiếm toàn văn không dấu trên `name + address_line`.

### `rooms` — Phòng (đồng thời là tin đăng)
Không có trạng thái "Nháp": nháp nằm ở app, phòng chỉ được tạo khi bấm gửi duyệt.

| Trường | Ý nghĩa |
|---|---|
| `property_id` | Thuộc dãy trọ nào → `properties`. |
| `title` | Tiêu đề tin, 20–100 ký tự. |
| `room_code` | Mã/số phòng nội bộ của chủ (VD: "P.203"). Không trùng trong một dãy, không phân biệt hoa thường (`ux_rooms_property_room_code`, bỏ qua phòng đã xóa). |
| `room_type` | `BoardingRoom` (phòng trọ), `MiniApartment` (căn hộ mini), `Dormitory` (ký túc xá/sleepbox), `WholeHouse` (nguyên căn). |
| `area_m2` | Diện tích 5–200 m². |
| `floor` | Tầng. |
| `max_occupants` | Số người tối đa 1–10. |
| `gender_restriction` | `Any`, `Male` (chỉ nam), `Female` (chỉ nữ). |
| `monthly_rent` | Giá thuê tháng 300.000–50.000.000 đ. |
| `deposit` | Tiền cọc, tối đa 3 tháng tiền thuê (BR-12). |
| `description` | Mô tả 50–3000 ký tự. |
| `images` | Mảng JSON `[{"publicId", "url"}]`, 3–15 ảnh, ảnh đầu là ảnh bìa. |
| `amenity_ids` | Mảng id tiện ích (`amenities.id`). |
| `status` | Tình trạng phòng do chủ đặt: `Available` (còn trống), `AvailableSoon` (sắp trống), `Rented` (đã thuê), `Hidden` (chủ tự ẩn). |
| `available_from` | Ngày trống; bắt buộc khi `AvailableSoon`. |
| `approval_status` | Kiểm duyệt do Admin: `PendingReview`, `Approved`, `Rejected`, `Suspended` (đình chỉ). |
| `rejection_reasons` | Mảng lý do từ chối: `WrongPhotos`, `WrongInformation`, `Violation`, `Duplicate`, `Other`. Từ chối phải có ≥ 1 lý do. |
| `rejection_note` | Ghi chú thêm của Admin. |
| `submitted_at` | Lúc gửi duyệt gần nhất. |
| `reviewed_at` / `reviewed_by_id` | Lúc duyệt và Admin nào duyệt. |
| `approved_snapshot` | Bản JSON của tin lúc được duyệt gần nhất, để Admin so sánh khi chủ sửa tin. |
| `last_confirmed_at` | Lần cuối chủ cập nhật/xác nhận còn trống. Sau 30 ngày nhắc, 45 ngày tự ẩn (BR-15). |
| `rating_average` / `rating_count` | Điểm trung bình và số lượt đánh giá (lưu sẵn để sắp xếp nhanh, tính lại khi có review). |
| `boost_started_at` / `boost_ends_at` | Khoảng thời gian tin đang được đẩy nổi bật. Mua thêm khi đang đẩy thì chỉ cộng `boost_ends_at`. |
| `deleted_at` | Xóa mềm. |

Tin hiện trên kết quả tìm kiếm = `approval_status = Approved` + `status` là `Available`/`AvailableSoon` + chưa xóa (BR-20).

### `property_campus_travel` — Khoảng cách/thời gian từ dãy trọ đến trường
Tính sẵn bằng OpenRouteService cho mọi cơ sở trường trong bán kính 10 km, để lọc "cách trường ≤ 15 phút xe máy" mà không phải gọi API lúc tìm.

| Trường | Ý nghĩa |
|---|---|
| `property_id` + `campus_id` | Khóa chính ghép: một cặp dãy trọ – cơ sở trường. |
| `straight_line_meters` | Khoảng cách chim bay (m), ≤ 10.000. |
| `road_distance_meters` | Quãng đường thực theo đường đi (m). |
| `walk_seconds` | Thời gian đi bộ (giây). |
| `bike_seconds` | Thời gian đi xe đạp. |
| `motorbike_seconds` | Thời gian đi xe máy (lấy gần đúng từ profile ô tô). |
| `computed_at` | Lúc tính. Null = mới có khoảng cách chim bay, chưa gọi API. |

### `room_events` — Lượt xem và lượt bấm "Hiện số"
Phục vụ thống kê cho chủ trọ và "đã xem gần đây". Job xóa dòng quá 30 ngày.

| Trường | Ý nghĩa |
|---|---|
| `room_id` | Phòng nào. |
| `viewer_key` | Ai xem: `u:{userId}` nếu đăng nhập, `d:{deviceId}` nếu là khách. Mỗi người chỉ tính 1 View/phòng/24 giờ; chủ xem tin mình không tính. |
| `event_type` | `View` (xem tin) hoặc `PhoneReveal` (bấm hiện số điện thoại). |

---

## 4. Đẩy tin (trả phí)

Danh sách gói và giá nằm trong `appsettings`, không có bảng.

### `boost_orders` — Đơn mua gói đẩy tin
Chủ trọ mua gói → hệ thống tạo đơn kèm mã → chủ chuyển khoản qua SePay ghi mã đó → webhook SePay báo tiền về → đơn thành `Paid` và phòng được đẩy.

| Trường | Ý nghĩa |
|---|---|
| `order_code` | Mã thanh toán duy nhất, người mua ghi vào nội dung chuyển khoản. |
| `landlord_id` | Người mua. |
| `room_id` | Phòng được đẩy. |
| `package_code` | Mã gói (khớp với cấu hình). |
| `amount` | Số tiền phải trả (chép từ cấu hình lúc tạo đơn, đổi giá sau không ảnh hưởng). |
| `duration_days` | Số ngày đẩy. |
| `status` | `Pending` (chờ tiền), `Paid`, `Expired` (quá 15 phút chưa trả), `Underpaid` (chuyển thiếu). |
| `expires_at` | Hạn thanh toán (15 phút). Tiền về muộn mà đúng mã, đủ tiền vẫn kích hoạt. |
| `paid_at` / `paid_amount` | Lúc nhận tiền và số tiền thực nhận. |
| `boost_starts_at` / `boost_ends_at` | Khoảng thời gian đẩy mà đơn này mang lại. |

Chống 2 webhook xử lý cùng đơn cùng lúc bằng cột hệ thống `xmin` (optimistic concurrency).

### `payment_webhook_logs` — Nhật ký webhook thanh toán
Lưu **mọi** webhook SePay gửi tới, kể cả giao dịch không khớp đơn nào, để đối soát.

| Trường | Ý nghĩa |
|---|---|
| `provider` | Nhà cung cấp, mặc định `SePay`. |
| `provider_transaction_id` | Mã giao dịch phía SePay. Cặp (`provider`, mã này) là duy nhất ⇒ một giao dịch chỉ xử lý một lần (BR-93). |
| `amount` | Số tiền. |
| `content` | Nội dung chuyển khoản (chứa `order_code`). |
| `reference_code` | Mã tham chiếu ngân hàng. |
| `transaction_at` | Lúc giao dịch ở ngân hàng. |
| `received_at` | Lúc server nhận webhook. |
| `matched_order_id` | Đơn khớp được → `boost_orders`. |
| `result` | `Matched`, `LatePayment` (về muộn), `Underpaid` (thiếu), `NoMatchingOrder` (không tìm thấy đơn), `Ignored`. |
| `raw_payload` | Nguyên văn JSON SePay gửi. |

---

## 5. Tương tác

### `favorites` — Tin đã lưu
| Trường | Ý nghĩa |
|---|---|
| `user_id` + `room_id` | Khóa chính ghép: ai lưu phòng nào. Tối đa 200 tin/người (BR-37, kiểm tra ở service). |
| `created_at` | Lúc lưu. |

Phòng đã xóa/ẩn vẫn nằm trong danh sách với nhãn "Không còn hiển thị".

### `appointments` — Lịch hẹn xem phòng
| Trường | Ý nghĩa |
|---|---|
| `room_id` | Phòng muốn xem. |
| `tenant_id` | Người thuê đặt lịch. |
| `landlord_id` | Chủ trọ nhận lịch (lưu sẵn để truy vấn nhanh). |
| `scheduled_at` | Giờ hẹn (7:00–21:00, cách hiện tại ≥ 2 giờ — kiểm tra ở service). |
| `note` | Lời nhắn kèm. |
| `status` | `Pending` (chờ chủ), `Confirmed`, `Rejected`, `Cancelled`, `Expired` (quá giờ chưa xác nhận), `Completed`. |
| `confirmed_at` | Lúc chủ xác nhận. |
| `reject_reason` | Lý do từ chối (bắt buộc khi `Rejected`). |
| `cancel_reason` / `cancelled_by_id` | Lý do hủy và ai hủy (bắt buộc khi `Cancelled`). |

Mỗi người thuê chỉ có 1 lịch đang chờ/đã xác nhận cho một phòng (BR-32).

### `conversations` — Hội thoại
Một bảng cho 3 loại hội thoại, phân biệt bằng `type`:

- **RoomInquiry** — người thuê hỏi chủ về một phòng. `user_a` = người thuê, `user_b` = chủ, có `room_id`. Mỗi cặp (người thuê, phòng) chỉ một hội thoại.
- **Roommate** — chat ở ghép, đồng thời là lời mời ở ghép. `user_a` = người mời, `user_b` = người nhận. Chỉ chat được khi `request_status = Accepted`.
- **Household** — nhóm chat của những người cùng ở một lượt thuê, có `tenancy_id`; thành viên lấy từ `tenancy_members`.

| Trường | Ý nghĩa |
|---|---|
| `type` | `RoomInquiry`, `Roommate`, `Household`. |
| `room_id` | Chỉ có ở RoomInquiry. |
| `tenancy_id` | Chỉ có ở Household → `tenancies`. |
| `user_a_id` / `user_b_id` | Hai người trong hội thoại 1-1 (null ở Household). Không được trùng nhau. |
| `user_a_last_read_id` / `user_b_last_read_id` | Id tin nhắn cuối mỗi bên đã đọc → tính số tin chưa đọc. (Household lưu ở `tenancy_members.last_read_message_id`.) |
| `request_status` | Chỉ ở Roommate: `Pending`, `Accepted`, `Declined`, `Cancelled`, `Expired`. |
| `request_message` | Lời nhắn kèm lời mời ở ghép. |
| `request_expires_at` | Lời mời hết hạn sau 7 ngày. |
| `responded_at` | Lúc người nhận trả lời. |
| `last_message_at` | Lúc có tin nhắn mới nhất (để sắp xếp danh sách chat). |

### `messages` — Tin nhắn
| Trường | Ý nghĩa |
|---|---|
| `id` | bigint tự tăng → phân trang theo thứ tự chính xác. |
| `conversation_id` | Thuộc hội thoại nào. |
| `sender_id` | Người gửi; null = tin nhắn hệ thống. |
| `type` | `Text`, `Image`, `System` (VD: "A đã vào phòng"), `RoomCard` (thẻ giới thiệu phòng). |
| `content` | Nội dung chữ, ≤ 2000 ký tự. |
| `image_urls` | Mảng link ảnh, tối đa 5. |
| `deleted_at` | Thu hồi/xóa tin. |

### `user_blocks` — Chặn / ẩn người dùng
| Trường | Ý nghĩa |
|---|---|
| `blocker_id` | Người chặn. |
| `blocked_id` | Người bị chặn. |
| `kind` | `Block` = chặn hẳn (không nhắn, không thấy nhau). `HideRoommate` = chỉ ẩn hồ sơ ở ghép của người kia khỏi gợi ý. |

### `reviews` — Đánh giá phòng
| Trường | Ý nghĩa |
|---|---|
| `room_id` / `reviewer_id` | Phòng nào, ai đánh giá. Mỗi người 1 đánh giá/phòng. |
| `rating` | Số sao 1–5. |
| `comment` | Nội dung 10–1000 ký tự. Sửa được trong 7 ngày. |
| `landlord_reply` / `landlord_replied_at` | Chủ trọ trả lời (một lần). |
| `is_hidden` / `hidden_reason` | Admin ẩn đánh giá và lý do. |

### `reports` — Báo cáo vi phạm
| Trường | Ý nghĩa |
|---|---|
| `reporter_id` | Người báo cáo. |
| `target_type` | Loại đối tượng: `Room`, `User`, `Review`, `Message`, `RoommateProfile`, `Conversation`. |
| `target_id` | Id đối tượng (dạng chuỗi vì có thể là uuid hoặc số với tin nhắn). Không có khóa ngoại. |
| `reason` | `FakeOrScam`, `WrongInformation`, `AlreadyRented`, `Inappropriate`, `Other`. |
| `description` | Mô tả thêm. |
| `status` | `Open` (chưa xử lý), `Dismissed` (bỏ qua), `ActionTaken` (đã xử lý). |
| `action` | Biện pháp: `None`, `HideContent`, `LockUser`. |
| `handled_by_id` / `handled_at` / `handler_note` | Admin nào xử lý, lúc nào, ghi chú. |

Mỗi người chỉ có 1 báo cáo đang mở cho cùng một đối tượng.

### `notifications` — Thông báo trong app
Giữ 90 ngày.

| Trường | Ý nghĩa |
|---|---|
| `user_id` | Người nhận. |
| `type` | Loại thông báo (VD: `AppointmentConfirmed`), app dựa vào đây để chọn icon/màn hình. |
| `title` / `body` | Tiêu đề và nội dung. |
| `data` | JSON chứa id liên quan để bấm vào mở đúng màn hình, kèm `args` là giá trị gốc đã chèn vào `title`/`body` (tên người, tên phòng, giờ UTC ISO 8601, lý do...) để web/app dựng lại câu theo ngôn ngữ người dùng. Thông báo tạo trước 12/2026 không có `args`. |
| `read_at` | Lúc đọc; null = chưa đọc. |

---

## 6. Thuê phòng và hóa đơn

### `tenancies` — Lượt thuê
Ghi nhận "một nhóm người đang thuê một phòng" từ ngày bắt đầu đến ngày kết thúc. Có 2 kiểu:
- **Gắn phòng trên app**: có `room_id` và `landlord_id`, chủ trọ lập hóa đơn.
- **Phòng tự quản** (BR-59): `room_id` và `landlord_id` đều null — người thuê tự tạo để chia tiền với nhau, chủ không dùng app.

| Trường | Ý nghĩa |
|---|---|
| `room_id` | Phòng (null = tự quản). |
| `landlord_id` | Chủ trọ (null = tự quản). Hai trường này cùng null hoặc cùng có. |
| `created_by_id` | Ai tạo lượt thuê. |
| `display_name` | Tên hiển thị (VD: "Phòng 203 – Nhà trọ An Bình"). |
| `address_text` | Địa chỉ dạng chữ (chủ yếu cho phòng tự quản). |
| `start_date` / `end_date` | Ngày bắt đầu / kết thúc thuê. |
| `monthly_rent` / `deposit` | Tiền thuê, tiền cọc — chép từ phòng lúc tạo, phòng đổi giá sau không ảnh hưởng (BR-52). |
| `billing_day` | Ngày lập hóa đơn hằng tháng (1–28, tránh tháng 2 thiếu ngày). |
| `payment_due_days` | Số ngày được trả sau khi gửi hóa đơn (1–15, mặc định 5). |
| `invite_code` / `invite_code_expires_at` | Mã mời 6 ký tự để bạn cùng phòng tham gia, hiệu lực 48 giờ. |
| `status` | `Active` hoặc `Ended`. Chuyển sang `Ended` thì trigger tự cho mọi thành viên rời phòng và xóa lời mời đang chờ. |

Một phòng chỉ có tối đa 1 lượt thuê `Active` (BR-50).

### `tenancy_members` — Thành viên của lượt thuê
| Trường | Ý nghĩa |
|---|---|
| `tenancy_id` | Thuộc lượt thuê nào. |
| `user_id` | Tài khoản của thành viên; **null** = thành viên "tạm" chưa có tài khoản (chủ nhập tay tên), sau này gán `user_id` để gộp. |
| `display_name` / `phone` | Tên và SĐT hiển thị trong phòng. |
| `is_representative` | Người đại diện phòng (nhận hóa đơn, làm việc với chủ). Đúng 1 người/lượt thuê, phải là thành viên Active có tài khoản. |
| `status` | `Invited` (đã mời, chưa vào), `Active` (đang ở), `Left` (đã rời). |
| `invite_email` / `invite_phone` | Email/SĐT được mời. |
| `invited_by_id` | Ai mời. |
| `invite_expires_at` | Hạn lời mời (bắt buộc khi `Invited`). |
| `joined_at` / `left_at` | Ngày vào / ngày rời (dùng cả để chia tiền theo số ngày ở). |
| `last_read_message_id` | Tin nhắn cuối đã đọc trong nhóm chat Household. |

Một người chỉ đang ở (`Active`) tối đa 1 lượt thuê.

### `meter_readings` — Chỉ số đồng hồ điện nước theo kỳ
| Trường | Ý nghĩa |
|---|---|
| `tenancy_id` | Lượt thuê. |
| `period` | Kỳ, luôn là ngày 1 của tháng (VD: `2026-11-01`). |
| `is_initial` | Chỉ số đầu lúc bắt đầu thuê (mốc để tính tháng đầu). Mỗi lượt thuê 1 dòng initial; mỗi kỳ 1 dòng thường. |
| `electricity_reading` | Số điện hiện tại trên đồng hồ. |
| `water_reading` | Số nước hiện tại (null nếu nước không tính theo khối). |
| `electricity_old_final` / `electricity_new_start` | Chỉ dùng khi **thay đồng hồ điện** giữa kỳ: số cuối của đồng hồ cũ và số đầu của đồng hồ mới. Tiêu thụ = (cũ_cuối − kỳ trước) + (hiện tại − mới_đầu). |
| `water_old_final` / `water_new_start` | Tương tự cho đồng hồ nước. |
| `photo_url` | Ảnh chụp đồng hồ. |
| `ai_extracted` | Số được AI (Gemini) đọc từ ảnh. |
| `submitted_by_id` | Ai nhập (chủ hoặc người thuê). |
| `status` | `PendingConfirmation` (người thuê gửi, chờ chủ xác nhận) hoặc `Confirmed`. Chỉ số chưa xác nhận không dùng để lập hóa đơn. |
| `confirmed_by_id` / `confirmed_at` | Ai xác nhận, lúc nào. |

### `invoices` — Hóa đơn tháng
| Trường | Ý nghĩa |
|---|---|
| `tenancy_id` | Lượt thuê. |
| `period` | Kỳ (ngày 1 của tháng). Mỗi lượt thuê 1 hóa đơn/kỳ (không tính hóa đơn đã hủy). |
| `status` | `Draft` (nháp), `Sent` (đã gửi), `PartiallyPaid`, `Paid`, `Overdue` (quá hạn), `Cancelled`. |
| `sent_at` / `due_date` | Lúc gửi và hạn trả; bắt buộc khi đã ra khỏi trạng thái Nháp. |
| `total_amount` | Tổng tiền = tổng `invoice_items.amount`. |
| `paid_amount` | Tổng các khoản thanh toán đã được xác nhận. |
| `note` | Ghi chú. |
| `created_by_id` | Ai lập. |
| `cancelled_at` | Lúc hủy (có khi và chỉ khi `Cancelled`). |

Chống hai người sửa cùng lúc bằng cột hệ thống `xmin`.

### `invoice_items` — Dòng hóa đơn
| Trường | Ý nghĩa |
|---|---|
| `invoice_id` | Thuộc hóa đơn nào. |
| `item_type` | `Rent`, `Electricity`, `Water`, `Internet`, `Trash`, `Parking`, `Other`, `Discount` (giảm trừ). |
| `description` | Mô tả dòng (VD: "Điện 120 kWh"). |
| `quantity` | Số lượng (kWh, m³, số người…). |
| `unit_price` | Đơn giá, chép lúc lập — đổi giá sau không ảnh hưởng. |
| `amount` | Thành tiền. `Discount` phải ≤ 0, các loại khác ≥ 0. |
| `previous_reading` / `current_reading` | Chỉ số cũ/mới (chỉ có ở dòng điện, nước) để in lên hóa đơn. |
| `sort_order` | Thứ tự hiển thị. |

### `invoice_payments` — Khoản thanh toán hóa đơn
Người thuê bấm "Tôi đã chuyển khoản" → tạo dòng `Pending` → chủ xác nhận thì mới cộng vào `invoices.paid_amount`. Một hóa đơn có thể trả nhiều lần.

| Trường | Ý nghĩa |
|---|---|
| `invoice_id` | Trả cho hóa đơn nào. |
| `payer_member_id` | Thành viên nào trả → `tenancy_members`. |
| `amount` | Số tiền (> 0). |
| `method` | `BankTransfer` hoặc `Cash`. |
| `proof_image_url` | Ảnh chụp biên lai chuyển khoản. |
| `status` | `Pending`, `Confirmed`, `Rejected`. |
| `confirmed_by_id` / `confirmed_at` | Chủ xác nhận lúc nào. |

---

## 7. Ở ghép và chia tiền

### `roommate_profiles` — Hồ sơ tìm bạn ở ghép
Mỗi người tối đa 1 hồ sơ; khóa chính chính là `user_id`.

| Trường | Ý nghĩa |
|---|---|
| `user_id` | Chủ hồ sơ. |
| `is_active` | Người dùng tự bật/tắt; tự tắt nếu 60 ngày không cập nhật. |
| `suspended_at` | Bị tạm ẩn do bị 5 người báo cáo; chỉ Admin gỡ. Gợi ý chỉ lấy hồ sơ `is_active` và `suspended_at` null. |
| `campus_id` | Trường đang học. |
| `province_code` | Tỉnh muốn ở — lọc cứng, khác tỉnh không gợi ý. |
| `preferred_ward_ids` | Tối đa 5 xã/phường mong muốn. |
| `budget_min` / `budget_max` | Ngân sách 500.000–20.000.000 đ, min ≤ max. |
| `move_in_date` | Ngày muốn dọn vào. |
| `preferred_gender` | Muốn ở cùng: `Any`, `Male`, `Female`. |
| `sleep_schedule` | Giờ ngủ: `Early`, `Normal`, `Late`. |
| `cleanliness` | Mức gọn gàng 1–5. |
| `noise_tolerance` | Mức chịu ồn 1–5. |
| `smokes` | Có hút thuốc. |
| `has_pet` / `accepts_pet` | Có nuôi thú / chấp nhận ở cùng thú. |
| `guest_frequency` | Mức thường dẫn khách về: `Rarely`, `Sometimes`, `Often`. |
| `bio` | Giới thiệu bản thân. |
| `has_room` | Đã có phòng, đang tìm người ở cùng (ngược lại: chưa có phòng, tìm bạn cùng đi thuê). |
| `room_id` / `tenancy_id` | Phòng/lượt thuê đang có (nếu `has_room`). |
| `deactivated_at` | Lúc bị tắt (để biết đã tắt bao lâu). |

Các trường thói quen dùng để tính điểm phù hợp khi gợi ý.

### `shared_expenses` — Chi tiêu chung / trả nợ
Sổ chi tiêu chung của những người cùng phòng (giống Splitwise). Có 2 loại theo `kind`:
- **Expense** — một người trả tiền cho cả nhóm (đi chợ, chia hóa đơn tiền phòng…), có hiệu lực ngay (`Confirmed`), tối thiểu 1.000 đ.
- **Settlement** — một người trả nợ cho người khác; chỉ tính khi người nhận xác nhận.

| Trường | Ý nghĩa |
|---|---|
| `tenancy_id` | Thuộc phòng nào. |
| `kind` | `Expense` hoặc `Settlement`. |
| `title` | Tên khoản chi (bắt buộc với Expense). |
| `category` | `Invoice` (chia hóa đơn phòng), `Groceries`, `Utilities`, `Household`, `Other`. Chỉ Expense. |
| `amount` | Tổng tiền. |
| `paid_by_member_id` | Ai đã trả tiền → `tenancy_members`. |
| `expense_date` | Ngày chi. |
| `split_type` | Cách chia: `Equal` (chia đều), `Exact` (số tiền cụ thể), `Percentage` (theo %), `ByDays` (theo số ngày ở). Chỉ Expense. |
| `invoice_id` | Nếu là chia hóa đơn tiền phòng → `invoices`. Mỗi hóa đơn chỉ chia một lần. |
| `receipt_url` | Ảnh hóa đơn mua hàng. |
| `note` | Ghi chú. |
| `status` | `Pending`, `Confirmed`, `Rejected` (Expense luôn `Confirmed`). |
| `confirmed_at` | Lúc xác nhận. |
| `last_reminded_at` | Lần cuối nhắc người nhận xác nhận khoản trả nợ. |
| `created_by_id` | Ai tạo dòng. |
| `deleted_at` | Xóa mềm; lịch sử sửa/xóa ghi vào `audit_logs`. |

**Số dư mỗi người** = tổng `amount` mình đã trả − tổng phần mình phải chịu (từ `expense_shares`), chỉ tính dòng `Confirmed` chưa xóa. Dương = người khác nợ mình.

### `expense_shares` — Phần mỗi người phải chịu
| Trường | Ý nghĩa |
|---|---|
| `expense_id` + `member_id` | Khóa chính ghép: khoản chi nào, thành viên nào. |
| `amount` | Số tiền thành viên đó chịu, làm tròn xuống 1.000 đ. Với Settlement: đúng 1 dòng là người nhận tiền. |
| `percentage` | % (khi `split_type = Percentage`). |
| `days_stayed` | Số ngày ở (khi `split_type = ByDays`). |

---

## 8. Hệ thống

### `external_logs` — Nhật ký gọi dịch vụ ngoài
Mỗi lần gọi Gemini (AI), OpenRouteService (bản đồ) hoặc gửi email SMTP. Dùng để đếm hạn mức ngày, đếm lượt AI của từng người, và cache kết quả. Giữ 180 ngày.

| Trường | Ý nghĩa |
|---|---|
| `provider` | `Gemini`, `OpenRouteService`, `Smtp`. |
| `feature` | Chỉ có khi `Gemini`: `NlSearch` (tìm phòng bằng câu tự nhiên), `MeterOcr` (đọc ảnh đồng hồ), `ListingDescription` (viết mô tả tin). |
| `user_id` / `device_id` / `ip_address` | Ai gọi — để giới hạn lượt AI theo người, thiết bị, IP (BR-70). |
| `model` | Tên model AI. |
| `input_tokens` / `output_tokens` | Số token dùng. |
| `latency_ms` | Thời gian phản hồi. |
| `success` | Thành công hay lỗi. |
| `error_code` | Mã lỗi nếu có. |
| `counted_toward_quota` | Có trừ lượt không — `false` khi lỗi hoặc dùng lại kết quả cache. |
| `query_hash` | SHA-256 câu tìm kiếm đã chuẩn hóa; cùng hash trong 30 ngày thì dùng lại `result` thay vì gọi AI. |
| `result` | Kết quả JSON (với NlSearch là bộ lọc AI trích ra). |

### `audit_logs` — Nhật ký kiểm toán
Chỉ thêm, **không sửa, không xóa** (trigger chặn). Ghi thao tác của Admin và lịch sử sửa/xóa chi tiêu chung.

| Trường | Ý nghĩa |
|---|---|
| `actor_id` | Ai thực hiện. |
| `action` | Hành động (VD: `ApproveRoom`, `LockUser`, `UpdateExpense`). |
| `target_type` / `target_id` | Đối tượng bị tác động (VD: `Room` + id). |
| `reason` | Lý do. |
| `old_data` / `new_data` | Dữ liệu trước / sau (JSON). |

---

## Sơ đồ quan hệ chính (tóm tắt)

```
wards ─┬─ campuses ── property_campus_travel ── properties ── rooms
       └─ properties                                          │
users ─┬─ properties (chủ trọ)                                ├─ room_events, favorites, reviews
       ├─ refresh_tokens                                      ├─ appointments, boost_orders ── payment_webhook_logs
       ├─ roommate_profiles                                   └─ tenancies ─┬─ tenancy_members
       └─ conversations ── messages                                         ├─ meter_readings
                                                                            ├─ invoices ─┬─ invoice_items
                                                                            │            └─ invoice_payments
                                                                            ├─ shared_expenses ── expense_shares
                                                                            └─ conversations (Household)
```
