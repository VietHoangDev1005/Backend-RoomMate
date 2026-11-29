-- 2026-11-29: FR-AUTH-10 - đăng nhập bằng Google, Facebook. Lưu mã người dùng phía Google/Facebook để lần sau nhận ra tài khoản
-- (kể cả khi người dùng đổi email bên đó). Mỗi mã chỉ gắn một tài khoản.
ALTER TABLE users ADD COLUMN google_id varchar(64);
ALTER TABLE users ADD COLUMN facebook_id varchar(64);
COMMENT ON COLUMN users.google_id IS 'Mã người dùng Google (claim sub của ID token) - FR-AUTH-10.';
COMMENT ON COLUMN users.facebook_id IS 'Mã người dùng Facebook của app (user_id trong debug_token) - FR-AUTH-10.';
CREATE UNIQUE INDEX ux_users_google_id ON users (google_id) WHERE google_id IS NOT NULL;
CREATE UNIQUE INDEX ux_users_facebook_id ON users (facebook_id) WHERE facebook_id IS NOT NULL;
