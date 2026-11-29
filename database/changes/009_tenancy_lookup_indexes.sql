-- 2026-11-29: hóa đơn và chỉ số điện nước luôn được đọc theo lượt thuê (lịch sử hóa đơn, biểu đồ tiêu thụ, lập hóa đơn).
-- Các unique index sẵn có chỉ là index một phần (bỏ hóa đơn đã hủy, tách chỉ số đầu kỳ) nên truy vấn lấy tất cả không dùng được.
CREATE INDEX ix_invoices_tenancy_period ON invoices (tenancy_id, period);
CREATE INDEX ix_meter_readings_tenancy_period ON meter_readings (tenancy_id, period);
