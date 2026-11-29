-- 2026-11-29: FR-INV-07 - nhắc hạn thanh toán (trước hạn 1 ngày, đúng ngày hạn, mỗi 3 ngày khi quá hạn).
-- Lưu ngày (giờ Việt Nam) đã nhắc gần nhất để job chạy lại hoặc API khởi động lại không gửi trùng trong cùng ngày.
ALTER TABLE invoices ADD COLUMN last_reminder_date date;
COMMENT ON COLUMN invoices.last_reminder_date IS 'Ngày (giờ Việt Nam) đã gửi nhắc hạn gần nhất - FR-INV-07.';
