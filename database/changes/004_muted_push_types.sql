-- 2026-11-28: FR-NOTI-03 - người dùng tắt từng loại thông báo đẩy. Thông báo trong app vẫn lưu và hiện ở trung tâm thông báo;
-- chỉ bỏ gửi đẩy (FCM) cho các loại có trong mảng này. Giá trị là NotificationType trong RoomMate.Domain/Enums.
ALTER TABLE users ADD COLUMN muted_push_types text[] NOT NULL DEFAULT '{}';
COMMENT ON COLUMN users.muted_push_types IS 'Các loại thông báo đẩy người dùng đã tắt (FR-NOTI-03); thông báo trong app vẫn lưu.';
