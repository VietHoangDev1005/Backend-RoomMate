-- 2026-11-28: EF Core scaffold coi unique index có điều kiện trên MỘT cột khóa ngoại là quan hệ 1-1
-- (ví dụ Tenancy chỉ có một TenancyMember). Thêm vào mỗi index một cột mà điều kiện lọc đã cố định giá trị:
-- ràng buộc trong database giữ nguyên, còn entity sinh ra có đúng quan hệ 1-nhiều.
DROP INDEX IF EXISTS ux_tenancies_one_active_per_room;
CREATE UNIQUE INDEX ux_tenancies_one_active_per_room ON tenancies (room_id, status) WHERE status = 'Active' AND room_id IS NOT NULL;

DROP INDEX IF EXISTS ux_tenancy_members_one_representative;
CREATE UNIQUE INDEX ux_tenancy_members_one_representative ON tenancy_members (tenancy_id, is_representative) WHERE is_representative AND status = 'Active';

DROP INDEX IF EXISTS ux_tenancy_members_one_active_tenancy;
CREATE UNIQUE INDEX ux_tenancy_members_one_active_tenancy ON tenancy_members (user_id, status) WHERE user_id IS NOT NULL AND status = 'Active';

DROP INDEX IF EXISTS ux_meter_readings_initial;
CREATE UNIQUE INDEX ux_meter_readings_initial ON meter_readings (tenancy_id, is_initial) WHERE is_initial;

DROP INDEX IF EXISTS ux_shared_expenses_one_per_invoice;
CREATE UNIQUE INDEX ux_shared_expenses_one_per_invoice ON shared_expenses (invoice_id, kind) WHERE invoice_id IS NOT NULL AND deleted_at IS NULL;
