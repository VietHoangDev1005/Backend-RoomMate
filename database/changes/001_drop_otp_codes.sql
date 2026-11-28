-- 2026-11-28: OTP chuyển sang Redis (mã, số lần nhập sai, số lần gửi theo email và IP, mốc khóa 24 giờ).
-- Bảng otp_codes không còn dùng. schema.sql đã bỏ bảng này; script này dùng cho database đã tạo từ bản cũ.
DROP TABLE IF EXISTS otp_codes;
