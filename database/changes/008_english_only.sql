-- 2026-11-29: dữ liệu chỉ lưu tiếng Anh. Bỏ các cột song ngữ; app, web hiển thị tiếng Anh (người dùng dịch bằng trình duyệt nếu cần).
-- Tên tiện ích giữ bản tiếng Anh; tên trường giữ tên chính thức; bỏ ngôn ngữ giao diện của tài khoản (backend chỉ gửi tiếng Anh).
ALTER TABLE amenities DROP COLUMN name_vi;
ALTER TABLE amenities RENAME COLUMN name_en TO name;
COMMENT ON TABLE amenities IS 'Danh mục tiện ích, tên tiếng Anh. Chỉ ẩn, không xóa (BR-83) vì rooms.amenity_ids trỏ tới.';
ALTER TABLE campuses DROP COLUMN school_name_en;
ALTER TABLE users DROP COLUMN language;
