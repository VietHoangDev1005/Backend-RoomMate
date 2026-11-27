-- Kiểm tra nhanh schema RoomMate sau khi áp database/schema.sql.
-- Chạy: psql -h localhost -U postgres -d roommate_dev -f database/verify.sql
-- Mọi dữ liệu thử nằm trong một transaction và bị ROLLBACK ở cuối, không để lại gì.
\set ON_ERROR_STOP on
\pset footer off

\echo '== 1. Extension =='
SELECT extname, extversion FROM pg_extension WHERE extname IN ('postgis', 'citext', 'unaccent', 'pg_trgm') ORDER BY extname;

\echo '== 2. Số bảng nghiệp vụ (kỳ vọng 31) =='
SELECT count(*) AS business_tables FROM information_schema.tables
WHERE table_schema = 'public' AND table_type = 'BASE TABLE' AND table_name <> 'spatial_ref_sys';

\echo '== 3. Dữ liệu khởi tạo: 16 tiện ích =='
SELECT count(*) AS amenities FROM amenities;

BEGIN;

INSERT INTO wards (id, code, name, kind, province_code, province_name, province_kind)
VALUES (9001, 'W01', 'Phường Thử', 'Ward', 'T01', 'Thành phố Thử', 'City');

INSERT INTO users (id, role, email, phone, password_hash, full_name, terms_accepted_at, is_verified)
VALUES ('00000000-0000-7000-8000-000000000001', 'Landlord', 'Landlord@Example.com', '+84901234567', 'x', 'Chủ trọ thử', now(), true),
       ('00000000-0000-7000-8000-000000000002', 'Tenant', 'a@example.com', NULL, 'x', 'Sinh viên A', now(), true),
       ('00000000-0000-7000-8000-000000000003', 'Tenant', 'b@example.com', NULL, 'x', 'Sinh viên B', now(), true);

\echo '== 4. Email không phân biệt hoa thường; updated_at do trigger gán =='
UPDATE users SET full_name = 'Chủ trọ thử 2', updated_at = '2000-01-01' WHERE email = 'landlord@example.com';
SELECT full_name, updated_at > now() - interval '1 minute' AS updated_at_by_trigger FROM users WHERE email = 'landlord@example.com';

INSERT INTO campuses (id, school_name, school_short_name, name, address, ward_id, location)
VALUES ('00000000-0000-7000-8000-000000000011', 'Trường Đại học Bách khoa', 'HCMUT', 'Cơ sở 1', '268 Lý Thường Kiệt', 9001,
        ST_SetSRID(ST_MakePoint(106.6576, 10.7726), 4326)::geography);

INSERT INTO properties (id, landlord_id, name, address_line, ward_id, location, electricity_price, water_price, water_billing_type,
                        internet_fee, internet_billing_type, trash_fee, trash_billing_type, parking_fee, parking_billing_type)
VALUES ('00000000-0000-7000-8000-000000000020', '00000000-0000-7000-8000-000000000001', 'Dãy trọ thử', '12 Tô Hiến Thành', 9001,
        ST_SetSRID(ST_MakePoint(106.6650, 10.7760), 4326)::geography, 3500, 100000, 'PerPerson', 100000, 'PerRoom', 20000, 'PerRoom', 0, 'PerRoom');

INSERT INTO rooms (id, property_id, title, room_type, area_m2, max_occupants, gender_restriction, monthly_rent, deposit, description, images)
VALUES ('00000000-0000-7000-8000-000000000030', '00000000-0000-7000-8000-000000000020', 'Phòng trọ có gác lửng gần Bách Khoa',
        'BoardingRoom', 20.5, 3, 'Any', 3000000, 3000000,
        'Phòng mới xây, có máy lạnh, WC riêng, giờ giấc tự do, cách Đại học Bách Khoa khoảng 900 mét.',
        '[{"publicId":"a","url":"u1"},{"publicId":"b","url":"u2"},{"publicId":"c","url":"u3"}]');

\echo '== 5. Bán kính 2 km quanh cơ sở trường (PostGIS) =='
SELECT p.name, round(ST_Distance(p.location, c.location)) AS meters
FROM properties p, campuses c
WHERE c.id = '00000000-0000-7000-8000-000000000011' AND ST_DWithin(p.location, c.location, 2000);

\echo '== 6. Tìm không dấu theo tiêu đề ("gac lung bach khoa") và theo địa chỉ ("to hien thanh") =='
SELECT title FROM rooms WHERE public.f_search_vector(title || ' ' || description) @@ plainto_tsquery('simple', public.f_unaccent('gac lung bach khoa'));
SELECT name FROM properties WHERE public.f_search_vector(name || ' ' || address_line) @@ plainto_tsquery('simple', public.f_unaccent('to hien thanh'));

\echo '== 7. So khớp tên trường gần đúng (pg_trgm): "bach khoa" =='
SELECT school_name, round(similarity(public.f_unaccent(lower(school_name)), 'bach khoa')::numeric, 2) AS score
FROM campuses WHERE public.f_unaccent(lower(school_name)) % 'bach khoa';

\echo '== 8. Xóa tài khoản chưa xác minh: dòng OTP vẫn còn (để giữ bộ đếm và mốc khóa 24 giờ) =='
INSERT INTO users (id, role, email, password_hash, full_name, terms_accepted_at)
VALUES ('00000000-0000-7000-8000-000000000009', 'Tenant', 'spam@example.com', 'x', 'Chưa xác minh', now());
INSERT INTO otp_codes (email, user_id, purpose, code_hash, expires_at)
SELECT 'spam@example.com', '00000000-0000-7000-8000-000000000009', 'Register', 'h', now() + interval '1 minute' FROM generate_series(1, 5);
UPDATE otp_codes SET locked_at = now() WHERE id = (SELECT id FROM otp_codes WHERE email = 'spam@example.com' ORDER BY id DESC LIMIT 1);
DELETE FROM users WHERE id = '00000000-0000-7000-8000-000000000009';
SELECT count(*) AS otp_rows_left, count(locked_at) AS lock_rows, bool_and(user_id IS NULL) AS user_id_cleared
FROM otp_codes WHERE email = 'spam@example.com';

\echo '== 9. Kết thúc lượt thuê: trigger cho thành viên rời phòng, người đó vào được lượt thuê mới =='
INSERT INTO tenancies (id, room_id, landlord_id, created_by_id, display_name, start_date, monthly_rent, billing_day)
VALUES ('00000000-0000-7000-8000-000000000040', '00000000-0000-7000-8000-000000000030', '00000000-0000-7000-8000-000000000001',
        '00000000-0000-7000-8000-000000000001', 'Phòng 101', current_date - 30, 3000000, 5);
INSERT INTO tenancy_members (tenancy_id, user_id, display_name, is_representative, status, joined_at)
VALUES ('00000000-0000-7000-8000-000000000040', '00000000-0000-7000-8000-000000000002', 'Sinh viên A', true, 'Active', current_date - 30);
UPDATE tenancies SET status = 'Ended', end_date = current_date WHERE id = '00000000-0000-7000-8000-000000000040';
SELECT status, left_at = current_date AS left_today, is_representative FROM tenancy_members WHERE tenancy_id = '00000000-0000-7000-8000-000000000040';
INSERT INTO tenancies (id, created_by_id, display_name, start_date, monthly_rent, billing_day)
VALUES ('00000000-0000-7000-8000-000000000041', '00000000-0000-7000-8000-000000000002', 'Phòng tự quản', current_date, 2000000, 5);
INSERT INTO tenancy_members (tenancy_id, user_id, display_name, is_representative, status, joined_at)
VALUES ('00000000-0000-7000-8000-000000000041', '00000000-0000-7000-8000-000000000002', 'Sinh viên A', true, 'Active', current_date);
SELECT count(*) AS active_memberships_of_a FROM tenancy_members WHERE user_id = '00000000-0000-7000-8000-000000000002' AND status = 'Active';

\echo '== 10. Các ràng buộc phải chặn dữ liệu sai (mỗi dòng nên là "blocked") =='
DO $$
DECLARE
    room_cols text := 'property_id, title, room_type, area_m2, max_occupants, gender_restriction, monthly_rent, deposit, description, images';
    room_ok   text := $v$'00000000-0000-7000-8000-000000000020', 'Phòng trọ thử nghiệm hợp lệ', 'BoardingRoom', 20, 2, 'Any'$v$;
    imgs      text := $v$'[{"url":"1"},{"url":"2"},{"url":"3"}]'$v$;
    tests text[][] := ARRAY[
        ['BR-12 giá thuê < 300.000',
         format('INSERT INTO rooms (%s) VALUES (%s, 3000, 0, repeat(''x'', 60), %s)', room_cols, room_ok, imgs)],
        ['BR-12 cọc > 3 tháng',
         format('INSERT INTO rooms (%s) VALUES (%s, 3000000, 9999999, repeat(''x'', 60), %s)', room_cols, room_ok, imgs)],
        ['BR-12 chỉ 2 ảnh',
         format('INSERT INTO rooms (%s) VALUES (%s, 3000000, 0, repeat(''x'', 60), ''[{"url":"1"},{"url":"2"}]'')', room_cols, room_ok)],
        ['BR-12 tiêu đề < 20 ký tự',
         $q$UPDATE rooms SET title = 'Phòng đẹp' WHERE id = '00000000-0000-7000-8000-000000000030'$q$],
        ['BR-14 Sắp trống thiếu ngày trống',
         $q$UPDATE rooms SET status = 'AvailableSoon', available_from = NULL WHERE id = '00000000-0000-7000-8000-000000000030'$q$],
        ['BR-18 từ chối không có lý do',
         $q$UPDATE rooms SET approval_status = 'Rejected' WHERE id = '00000000-0000-7000-8000-000000000030'$q$],
        ['BR-18 lý do từ chối ngoài danh sách',
         $q$UPDATE rooms SET approval_status = 'Rejected', rejection_reasons = '{Ugly}' WHERE id = '00000000-0000-7000-8000-000000000030'$q$],
        ['BR-13 vị trí ngoài Việt Nam (Bangkok)',
         $q$UPDATE properties SET location = ST_SetSRID(ST_MakePoint(100.5, 13.75), 4326)::geography WHERE id = '00000000-0000-7000-8000-000000000020'$q$],
        ['BR-16 giá điện > 10.000',
         $q$UPDATE properties SET electricity_price = 20000 WHERE id = '00000000-0000-7000-8000-000000000020'$q$],
        ['BR-02 trùng email khác hoa thường',
         $q$INSERT INTO users (role, email, password_hash, full_name, terms_accepted_at) VALUES ('Tenant', 'LANDLORD@example.com', 'x', 'Trùng', now())$q$],
        ['BR-02 số điện thoại sai định dạng',
         $q$UPDATE users SET phone = '0901234567' WHERE id = '00000000-0000-7000-8000-000000000002'$q$],
        ['BR-02 Chủ trọ không có số điện thoại',
         $q$INSERT INTO users (role, email, password_hash, full_name, terms_accepted_at) VALUES ('Landlord', 'nophone@example.com', 'x', 'Chủ trọ', now())$q$],
        ['BR-82 khóa tài khoản không có lý do',
         $q$UPDATE users SET status = 'Locked' WHERE id = '00000000-0000-7000-8000-000000000002'$q$],
        ['BR-03 nhập sai OTP lần thứ 6',
         $q$UPDATE otp_codes SET failed_attempts = 6 WHERE email = 'spam@example.com'$q$],
        ['BR-32 hai lịch đang chờ cùng phòng',
         $q$INSERT INTO appointments (room_id, tenant_id, landlord_id, scheduled_at) VALUES
            ('00000000-0000-7000-8000-000000000030', '00000000-0000-7000-8000-000000000002', '00000000-0000-7000-8000-000000000001', now() + interval '1 day'),
            ('00000000-0000-7000-8000-000000000030', '00000000-0000-7000-8000-000000000002', '00000000-0000-7000-8000-000000000001', now() + interval '2 day')$q$],
        ['BR-33 hủy lịch không có lý do',
         $q$INSERT INTO appointments (room_id, tenant_id, landlord_id, scheduled_at, status) VALUES
            ('00000000-0000-7000-8000-000000000030', '00000000-0000-7000-8000-000000000003', '00000000-0000-7000-8000-000000000001', now() + interval '1 day', 'Cancelled')$q$],
        ['BR-30 hai hội thoại hỏi cùng phòng',
         $q$INSERT INTO conversations (type, room_id, user_a_id, user_b_id) VALUES
            ('RoomInquiry', '00000000-0000-7000-8000-000000000030', '00000000-0000-7000-8000-000000000002', '00000000-0000-7000-8000-000000000001'),
            ('RoomInquiry', '00000000-0000-7000-8000-000000000030', '00000000-0000-7000-8000-000000000002', '00000000-0000-7000-8000-000000000001')$q$],
        ['BR-44 A mời B và B mời A cùng lúc',
         $q$INSERT INTO conversations (type, user_a_id, user_b_id, request_status, request_expires_at) VALUES
            ('Roommate', '00000000-0000-7000-8000-000000000002', '00000000-0000-7000-8000-000000000003', 'Pending', now() + interval '7 day'),
            ('Roommate', '00000000-0000-7000-8000-000000000003', '00000000-0000-7000-8000-000000000002', 'Pending', now() + interval '7 day')$q$],
        ['BR-50 hai lượt thuê đang hoạt động cùng phòng',
         $q$INSERT INTO tenancies (room_id, landlord_id, created_by_id, display_name, start_date, monthly_rent, billing_day) VALUES
            ('00000000-0000-7000-8000-000000000030', '00000000-0000-7000-8000-000000000001', '00000000-0000-7000-8000-000000000001', 'A', current_date, 3000000, 5),
            ('00000000-0000-7000-8000-000000000030', '00000000-0000-7000-8000-000000000001', '00000000-0000-7000-8000-000000000001', 'B', current_date, 3000000, 5)$q$],
        ['BR-51 một người đang ở hai lượt thuê',
         $q$INSERT INTO tenancy_members (tenancy_id, user_id, display_name, status, joined_at)
            SELECT '00000000-0000-7000-8000-000000000041', '00000000-0000-7000-8000-000000000002', 'A lần 2', 'Active', current_date$q$],
        ['BR-53 ngày chốt = 30',
         $q$INSERT INTO tenancies (created_by_id, display_name, start_date, monthly_rent, billing_day)
            VALUES ('00000000-0000-7000-8000-000000000002', 'Phòng tự quản', current_date, 2000000, 30)$q$],
        ['BR-54 thay đồng hồ nhưng thiếu chỉ số đầu đồng hồ mới',
         $q$INSERT INTO meter_readings (tenancy_id, period, electricity_reading, electricity_old_final, submitted_by_id, status)
            VALUES ('00000000-0000-7000-8000-000000000041', date_trunc('month', current_date), 120, 980, '00000000-0000-7000-8000-000000000002', 'Confirmed')$q$],
        ['BR-91 thời gian đẩy chỉ có ngày kết thúc',
         $q$UPDATE rooms SET boost_ends_at = now() + interval '3 day' WHERE id = '00000000-0000-7000-8000-000000000030'$q$],
        ['BR-54 thay đồng hồ nước khi phòng không có chỉ số nước',
         $q$INSERT INTO meter_readings (tenancy_id, period, electricity_reading, water_old_final, water_new_start, submitted_by_id, status)
            VALUES ('00000000-0000-7000-8000-000000000041', date_trunc('month', current_date), 120, 50, 0, '00000000-0000-7000-8000-000000000002', 'Confirmed')$q$],
        ['BR-56 dòng giảm trừ có số dương',
         $q$WITH inv AS (INSERT INTO invoices (tenancy_id, period, created_by_id)
                VALUES ('00000000-0000-7000-8000-000000000041', date_trunc('month', current_date), '00000000-0000-7000-8000-000000000002') RETURNING id)
            INSERT INTO invoice_items (invoice_id, item_type, description, quantity, unit_price, amount)
            SELECT id, 'Discount', 'Giảm', 1, 50000, 50000 FROM inv$q$],
        ['BR-60 chi tiêu < 1.000 đ',
         $q$INSERT INTO shared_expenses (tenancy_id, kind, title, category, amount, paid_by_member_id, expense_date, split_type, status, created_by_id)
            SELECT '00000000-0000-7000-8000-000000000041', 'Expense', 'Nước rửa chén', 'Household', 500, id, current_date, 'Equal', 'Confirmed',
                   '00000000-0000-7000-8000-000000000002' FROM tenancy_members WHERE tenancy_id = '00000000-0000-7000-8000-000000000041'$q$],
        ['BR-34 đánh giá 6 sao',
         $q$INSERT INTO reviews (room_id, reviewer_id, rating, comment)
            VALUES ('00000000-0000-7000-8000-000000000030', '00000000-0000-7000-8000-000000000002', 6, 'Phòng rất tốt, chủ trọ dễ thương')$q$],
        ['BR-81 sửa nhật ký',
         $q$WITH ins AS (INSERT INTO audit_logs (actor_id, action, target_type, target_id)
                VALUES ('00000000-0000-7000-8000-000000000001', 'ApproveRoom', 'Room', 'x') RETURNING id)
            SELECT 1; UPDATE audit_logs SET reason = 'sửa' WHERE target_id = 'x'$q$]
    ];
    i int;
BEGIN
    FOR i IN 1 .. array_length(tests, 1) LOOP
        BEGIN
            EXECUTE tests[i][2];
            RAISE NOTICE 'NOT BLOCKED  %', tests[i][1];
        EXCEPTION WHEN others THEN
            RAISE NOTICE 'blocked      %  (%)', tests[i][1], SQLERRM;
        END;
    END LOOP;
END $$;

ROLLBACK;

\echo '== 11. Đã rollback: dữ liệu thử không còn =='
SELECT count(*) AS leftover_users FROM users WHERE id::text LIKE '00000000-0000-7000-8000-%';
