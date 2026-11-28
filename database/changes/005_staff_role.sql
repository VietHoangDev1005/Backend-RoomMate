-- 2026-11-29: thêm vai trò Staff (nhân viên chăm sóc khách hàng) hỗ trợ Admin: duyệt tin, xử lý báo cáo, khóa người dùng.
-- Staff không tự đăng ký được; Admin tạo tài khoản Staff (POST /api/admin/staff).
ALTER TABLE users DROP CONSTRAINT users_role_check;
ALTER TABLE users ADD CONSTRAINT users_role_check CHECK (role IN ('Tenant', 'Landlord', 'Staff', 'Admin'));
