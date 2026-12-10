-- 2026-12-09: BR-12 mã phòng không trùng trong cùng một dãy trọ (không phân biệt hoa thường).
-- Phòng đã xóa (deleted_at) và phòng không có mã không tính. API đã báo 409 ROOM_CODE_TAKEN trước khi ghi;
-- index này chặn nốt trường hợp hai request tạo/sửa phòng chạy song song.
--
-- Database đã có dữ liệu: chạy câu dưới trước, có dòng nào thì đổi mã các phòng đó rồi mới tạo index.
--   SELECT property_id, lower(room_code) AS room_code, count(*)
--   FROM rooms WHERE deleted_at IS NULL AND room_code IS NOT NULL
--   GROUP BY 1, 2 HAVING count(*) > 1;
CREATE UNIQUE INDEX ux_rooms_property_room_code ON rooms (property_id, lower(room_code))
    WHERE deleted_at IS NULL AND room_code IS NOT NULL;
