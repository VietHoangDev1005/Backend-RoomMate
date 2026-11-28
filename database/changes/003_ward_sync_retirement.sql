-- 2026-11-28: danh mục xã/phường được đồng bộ tự động từ provinces.open-api.vn (WardSyncJob).
-- Khi Nhà nước sáp nhập, xã/phường cũ không bị xóa (dãy trọ, cơ sở trường vẫn trỏ tới nó) mà được đánh dấu retired_at
-- và trỏ tới xã/phường mới qua replaced_by_id. Xã/phường đã ngừng không xuất hiện trong lựa chọn mới.
ALTER TABLE wards ADD COLUMN retired_at timestamptz;
ALTER TABLE wards ADD COLUMN replaced_by_id integer REFERENCES wards (id) ON DELETE RESTRICT;
ALTER TABLE wards ADD CONSTRAINT ck_wards_replaced_by CHECK (
    replaced_by_id IS NULL OR (retired_at IS NOT NULL AND replaced_by_id <> id));
CREATE INDEX ix_wards_replaced_by_id ON wards (replaced_by_id);
COMMENT ON TABLE wards IS 'Xã/phường/đặc khu, kèm tỉnh/thành (địa giới 2 cấp từ 01/07/2025), đồng bộ từ provinces.open-api.vn theo mã của Quyết định 19/2025/QĐ-TTg.';
COMMENT ON COLUMN wards.code IS 'Mã đơn vị hành chính cấp xã do Nhà nước ban hành; khóa để đồng bộ.';
COMMENT ON COLUMN wards.retired_at IS 'Thời điểm xã/phường không còn trong danh mục (bị sáp nhập hoặc giải thể); null = đang dùng.';
COMMENT ON COLUMN wards.replaced_by_id IS 'Xã/phường mới tiếp nhận xã/phường đã ngừng; null nếu chưa xác định được (Admin xem log đồng bộ).';
