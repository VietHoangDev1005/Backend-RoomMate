-- 2026-11-29: dữ liệu chỉ lưu tiếng Anh. Bỏ các cột song ngữ; app, web hiển thị tiếng Anh (người dùng dịch bằng trình duyệt nếu cần).
-- Tên tiện ích giữ bản tiếng Anh; tên trường giữ tên chính thức; bỏ ngôn ngữ giao diện của tài khoản (backend chỉ gửi tiếng Anh).
ALTER TABLE amenities DROP COLUMN name_vi;
ALTER TABLE amenities RENAME COLUMN name_en TO name;
-- PostgreSQL 18 đặt tên cho ràng buộc NOT NULL theo tên cột lúc tạo; đổi theo tên cột mới cho khớp schema.sql (bản cũ hơn không có).
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'amenities_name_en_not_null' AND conrelid = 'amenities'::regclass) THEN
        ALTER TABLE amenities RENAME CONSTRAINT amenities_name_en_not_null TO amenities_name_not_null;
    END IF;
END $$;
COMMENT ON TABLE amenities IS 'Danh mục tiện ích, tên tiếng Anh. Chỉ ẩn, không xóa (BR-83) vì rooms.amenity_ids trỏ tới.';
ALTER TABLE campuses DROP COLUMN school_name_en;
ALTER TABLE users DROP COLUMN language;
