using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;
using RoomMate.Domain.Entities;

namespace RoomMate.Infrastructure.DBContext;

public partial class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    public virtual DbSet<Amenity> Amenities { get; set; }

    public virtual DbSet<Appointment> Appointments { get; set; }

    public virtual DbSet<AuditLog> AuditLogs { get; set; }

    public virtual DbSet<BoostOrder> BoostOrders { get; set; }

    public virtual DbSet<Campus> Campuses { get; set; }

    public virtual DbSet<Conversation> Conversations { get; set; }

    public virtual DbSet<ExpenseShare> ExpenseShares { get; set; }

    public virtual DbSet<ExternalLog> ExternalLogs { get; set; }

    public virtual DbSet<Favorite> Favorites { get; set; }

    public virtual DbSet<Invoice> Invoices { get; set; }

    public virtual DbSet<InvoiceItem> InvoiceItems { get; set; }

    public virtual DbSet<InvoicePayment> InvoicePayments { get; set; }

    public virtual DbSet<Message> Messages { get; set; }

    public virtual DbSet<MeterReading> MeterReadings { get; set; }

    public virtual DbSet<Notification> Notifications { get; set; }

    public virtual DbSet<OtpCode> OtpCodes { get; set; }

    public virtual DbSet<PaymentWebhookLog> PaymentWebhookLogs { get; set; }

    public virtual DbSet<Property> Properties { get; set; }

    public virtual DbSet<PropertyCampusTravel> PropertyCampusTravels { get; set; }

    public virtual DbSet<RefreshToken> RefreshTokens { get; set; }

    public virtual DbSet<Report> Reports { get; set; }

    public virtual DbSet<Review> Reviews { get; set; }

    public virtual DbSet<Room> Rooms { get; set; }

    public virtual DbSet<RoomEvent> RoomEvents { get; set; }

    public virtual DbSet<RoommateProfile> RoommateProfiles { get; set; }

    public virtual DbSet<SharedExpense> SharedExpenses { get; set; }

    public virtual DbSet<Tenancy> Tenancies { get; set; }

    public virtual DbSet<TenancyMember> TenancyMembers { get; set; }

    public virtual DbSet<User> Users { get; set; }

    public virtual DbSet<UserBlock> UserBlocks { get; set; }

    public virtual DbSet<Ward> Wards { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder
            .HasPostgresEnum("auth", "aal_level", new[] { "aal1", "aal2", "aal3" })
            .HasPostgresEnum("auth", "code_challenge_method", new[] { "s256", "plain" })
            .HasPostgresEnum("auth", "factor_status", new[] { "unverified", "verified" })
            .HasPostgresEnum("auth", "factor_type", new[] { "totp", "webauthn", "phone", "recovery_code" })
            .HasPostgresEnum("auth", "oauth_authorization_status", new[] { "pending", "approved", "denied", "expired" })
            .HasPostgresEnum("auth", "oauth_client_type", new[] { "public", "confidential" })
            .HasPostgresEnum("auth", "oauth_registration_type", new[] { "dynamic", "manual" })
            .HasPostgresEnum("auth", "oauth_response_type", new[] { "code" })
            .HasPostgresEnum("auth", "one_time_token_type", new[] { "confirmation_token", "reauthentication_token", "recovery_token", "email_change_token_new", "email_change_token_current", "phone_change_token" })
            .HasPostgresEnum("realtime", "action", new[] { "INSERT", "UPDATE", "DELETE", "TRUNCATE", "ERROR" })
            .HasPostgresEnum("realtime", "equality_op", new[] { "eq", "neq", "lt", "lte", "gt", "gte", "in", "like", "ilike", "is", "match", "imatch", "isdistinct" })
            .HasPostgresEnum("storage", "buckettype", new[] { "STANDARD", "ANALYTICS", "VECTOR" })
            .HasPostgresExtension("extensions", "pg_stat_statements")
            .HasPostgresExtension("extensions", "pgcrypto")
            .HasPostgresExtension("extensions", "uuid-ossp")
            .HasPostgresExtension("citext")
            .HasPostgresExtension("pg_trgm")
            .HasPostgresExtension("postgis")
            .HasPostgresExtension("unaccent")
            .HasPostgresExtension("vault", "supabase_vault");

        modelBuilder.Entity<Amenity>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("amenities_pkey");

            entity.ToTable("amenities", tb => tb.HasComment("Danh mục tiện ích, tên hai ngôn ngữ (NFR-16). Chỉ ẩn, không xóa (BR-83) vì rooms.amenity_ids trỏ tới."));

            entity.HasIndex(e => e.Code, "amenities_code_key").IsUnique();

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.Code)
                .HasMaxLength(50)
                .HasColumnName("code");
            entity.Property(e => e.Icon)
                .HasMaxLength(50)
                .HasColumnName("icon");
            entity.Property(e => e.IsHidden).HasColumnName("is_hidden");
            entity.Property(e => e.NameEn)
                .HasMaxLength(100)
                .HasColumnName("name_en");
            entity.Property(e => e.NameVi)
                .HasMaxLength(100)
                .HasColumnName("name_vi");
            entity.Property(e => e.SortOrder).HasColumnName("sort_order");
        });

        modelBuilder.Entity<Appointment>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("appointments_pkey");

            entity.ToTable("appointments", tb => tb.HasComment("Lịch xem phòng - BR-32, BR-33. Khung giờ 7:00-21:00 và cách hiện tại ít nhất 2 giờ kiểm tra ở service."));

            entity.HasIndex(e => new { e.LandlordId, e.ScheduledAt }, "ix_appointments_landlord");

            entity.HasIndex(e => new { e.Status, e.ScheduledAt }, "ix_appointments_status");

            entity.HasIndex(e => new { e.TenantId, e.Status }, "ix_appointments_tenant");

            entity.HasIndex(e => new { e.RoomId, e.TenantId }, "ux_appointments_one_active_per_room")
                .IsUnique()
                .HasFilter("((status)::text = ANY ((ARRAY['Pending'::character varying, 'Confirmed'::character varying])::text[]))");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuidv7()")
                .HasColumnName("id");
            entity.Property(e => e.CancelReason)
                .HasMaxLength(500)
                .HasColumnName("cancel_reason");
            entity.Property(e => e.CancelledById).HasColumnName("cancelled_by_id");
            entity.Property(e => e.ConfirmedAt).HasColumnName("confirmed_at");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.LandlordId).HasColumnName("landlord_id");
            entity.Property(e => e.Note)
                .HasMaxLength(500)
                .HasColumnName("note");
            entity.Property(e => e.RejectReason)
                .HasMaxLength(500)
                .HasColumnName("reject_reason");
            entity.Property(e => e.RoomId).HasColumnName("room_id");
            entity.Property(e => e.ScheduledAt).HasColumnName("scheduled_at");
            entity.Property(e => e.Status)
                .HasMaxLength(16)
                .HasDefaultValueSql("'Pending'::character varying")
                .HasColumnName("status");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.CancelledBy).WithMany(p => p.AppointmentCancelledBies)
                .HasForeignKey(d => d.CancelledById)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("appointments_cancelled_by_id_fkey");

            entity.HasOne(d => d.Landlord).WithMany(p => p.AppointmentLandlords)
                .HasForeignKey(d => d.LandlordId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("appointments_landlord_id_fkey");

            entity.HasOne(d => d.Room).WithMany(p => p.Appointments)
                .HasForeignKey(d => d.RoomId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("appointments_room_id_fkey");

            entity.HasOne(d => d.Tenant).WithMany(p => p.AppointmentTenants)
                .HasForeignKey(d => d.TenantId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("appointments_tenant_id_fkey");
        });

        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("audit_logs_pkey");

            entity.ToTable("audit_logs", tb => tb.HasComment("Nhật ký chỉ thêm, không sửa, không xóa (trigger chặn): thao tác Admin (BR-81) và lịch sử sửa/xóa chi tiêu (BR-66, target_type = SharedExpense)."));

            entity.HasIndex(e => new { e.ActorId, e.CreatedAt }, "ix_audit_logs_actor");

            entity.HasIndex(e => new { e.TargetType, e.TargetId, e.CreatedAt }, "ix_audit_logs_target");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuidv7()")
                .HasColumnName("id");
            entity.Property(e => e.Action)
                .HasMaxLength(50)
                .HasColumnName("action");
            entity.Property(e => e.ActorId).HasColumnName("actor_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.NewData)
                .HasColumnType("jsonb")
                .HasColumnName("new_data");
            entity.Property(e => e.OldData)
                .HasColumnType("jsonb")
                .HasColumnName("old_data");
            entity.Property(e => e.Reason)
                .HasMaxLength(500)
                .HasColumnName("reason");
            entity.Property(e => e.TargetId)
                .HasMaxLength(64)
                .HasColumnName("target_id");
            entity.Property(e => e.TargetType)
                .HasMaxLength(50)
                .HasColumnName("target_type");

            entity.HasOne(d => d.Actor).WithMany(p => p.AuditLogs)
                .HasForeignKey(d => d.ActorId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("audit_logs_actor_id_fkey");
        });

        modelBuilder.Entity<BoostOrder>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("boost_orders_pkey");

            entity.ToTable("boost_orders", tb => tb.HasComment("Đơn mua gói đẩy tin, thanh toán chuyển khoản qua SePay - FR-BOOST-02, BR-93. Giá và thời hạn chép từ cấu hình lúc tạo đơn. Dùng cột hệ thống xmin chống xử lý webhook đồng thời."));

            entity.HasIndex(e => e.OrderCode, "boost_orders_order_code_key").IsUnique();

            entity.HasIndex(e => e.LandlordId, "ix_boost_orders_landlord_id");

            entity.HasIndex(e => e.RoomId, "ix_boost_orders_room_id");

            entity.HasIndex(e => new { e.Status, e.ExpiresAt }, "ix_boost_orders_status");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuidv7()")
                .HasColumnName("id");
            entity.Property(e => e.Amount).HasColumnName("amount");
            entity.Property(e => e.BoostEndsAt).HasColumnName("boost_ends_at");
            entity.Property(e => e.BoostStartsAt).HasColumnName("boost_starts_at");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.DurationDays).HasColumnName("duration_days");
            entity.Property(e => e.ExpiresAt)
                .HasComment("Hết hạn sau 15 phút chưa nhận tiền; tiền về muộn vẫn kích hoạt nếu đúng mã và đủ tiền.")
                .HasColumnName("expires_at");
            entity.Property(e => e.LandlordId).HasColumnName("landlord_id");
            entity.Property(e => e.OrderCode)
                .HasMaxLength(20)
                .HasComment("Mã thanh toán duy nhất, ghi trong nội dung chuyển khoản.")
                .HasColumnName("order_code");
            entity.Property(e => e.PackageCode)
                .HasMaxLength(30)
                .HasColumnName("package_code");
            entity.Property(e => e.PaidAmount).HasColumnName("paid_amount");
            entity.Property(e => e.PaidAt).HasColumnName("paid_at");
            entity.Property(e => e.RoomId).HasColumnName("room_id");
            entity.Property(e => e.Status)
                .HasMaxLength(16)
                .HasDefaultValueSql("'Pending'::character varying")
                .HasColumnName("status");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.Landlord).WithMany(p => p.BoostOrders)
                .HasForeignKey(d => d.LandlordId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("boost_orders_landlord_id_fkey");

            entity.HasOne(d => d.Room).WithMany(p => p.BoostOrders)
                .HasForeignKey(d => d.RoomId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("boost_orders_room_id_fkey");
        });

        modelBuilder.Entity<Campus>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("campuses_pkey");

            entity.ToTable("campuses", tb => tb.HasComment("Cơ sở trường, kèm thông tin trường. Danh mục đang được dùng thì chỉ ẩn, không xóa - BR-83."));

            entity.HasIndex(e => e.Location, "ix_campuses_location").HasMethod("gist");

            entity.HasIndex(e => e.WardId, "ix_campuses_ward_id");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuidv7()")
                .HasColumnName("id");
            entity.Property(e => e.Address)
                .HasMaxLength(300)
                .HasColumnName("address");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.IsHidden).HasColumnName("is_hidden");
            entity.Property(e => e.Location)
                .HasComment("NetTopologySuite: X = kinh độ, Y = vĩ độ.")
                .HasColumnType("geography(Point,4326)")
                .HasColumnName("location");
            entity.Property(e => e.Name)
                .HasMaxLength(200)
                .HasColumnName("name");
            entity.Property(e => e.SchoolLogoUrl)
                .HasMaxLength(500)
                .HasColumnName("school_logo_url");
            entity.Property(e => e.SchoolName)
                .HasMaxLength(200)
                .HasColumnName("school_name");
            entity.Property(e => e.SchoolNameEn)
                .HasMaxLength(200)
                .HasColumnName("school_name_en");
            entity.Property(e => e.SchoolShortName)
                .HasMaxLength(50)
                .HasColumnName("school_short_name");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
            entity.Property(e => e.WardId).HasColumnName("ward_id");

            entity.HasOne(d => d.Ward).WithMany(p => p.Campuses)
                .HasForeignKey(d => d.WardId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("campuses_ward_id_fkey");
        });

        modelBuilder.Entity<Conversation>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("conversations_pkey");

            entity.ToTable("conversations", tb => tb.HasComment("Hội thoại. RoomInquiry: a = người thuê, b = chủ trọ (BR-30). Roommate: cũng là lời mời ở ghép, a = người mời, b = người nhận; chỉ chat được khi request_status = Accepted (BR-44). Household: chat nhóm của lượt thuê, thành viên lấy từ tenancy_members."));

            entity.HasIndex(e => e.RequestExpiresAt, "ix_conversations_roommate_expiry").HasFilter("((request_status)::text = 'Pending'::text)");

            entity.HasIndex(e => new { e.UserAId, e.LastMessageAt }, "ix_conversations_user_a").IsDescending(false, true);

            entity.HasIndex(e => new { e.UserBId, e.LastMessageAt }, "ix_conversations_user_b").IsDescending(false, true);

            entity.HasIndex(e => e.TenancyId, "ux_conversations_household")
                .IsUnique()
                .HasFilter("((type)::text = 'Household'::text)");

            entity.HasIndex(e => new { e.RoomId, e.UserAId }, "ux_conversations_room_inquiry")
                .IsUnique()
                .HasFilter("((type)::text = 'RoomInquiry'::text)");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuidv7()")
                .HasColumnName("id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.LastMessageAt).HasColumnName("last_message_at");
            entity.Property(e => e.RequestExpiresAt)
                .HasComment("Lời mời ở ghép hết hạn sau 7 ngày; bị từ chối thì 30 ngày sau mới mời lại được (kiểm tra ở service).")
                .HasColumnName("request_expires_at");
            entity.Property(e => e.RequestMessage)
                .HasMaxLength(500)
                .HasColumnName("request_message");
            entity.Property(e => e.RequestStatus)
                .HasMaxLength(16)
                .HasColumnName("request_status");
            entity.Property(e => e.RespondedAt).HasColumnName("responded_at");
            entity.Property(e => e.RoomId).HasColumnName("room_id");
            entity.Property(e => e.TenancyId).HasColumnName("tenancy_id");
            entity.Property(e => e.Type)
                .HasMaxLength(16)
                .HasColumnName("type");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
            entity.Property(e => e.UserAId).HasColumnName("user_a_id");
            entity.Property(e => e.UserALastReadId)
                .HasComment("Id tin nhắn cuối người a đã đọc (không có khóa ngoại để tránh vòng tham chiếu với messages). Household lưu ở tenancy_members.last_read_message_id.")
                .HasColumnName("user_a_last_read_id");
            entity.Property(e => e.UserBId).HasColumnName("user_b_id");
            entity.Property(e => e.UserBLastReadId).HasColumnName("user_b_last_read_id");

            entity.HasOne(d => d.Room).WithMany(p => p.Conversations)
                .HasForeignKey(d => d.RoomId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("conversations_room_id_fkey");

            entity.HasOne(d => d.Tenancy).WithOne(p => p.Conversation)
                .HasForeignKey<Conversation>(d => d.TenancyId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_conversations_tenancy");

            entity.HasOne(d => d.UserA).WithMany(p => p.ConversationUserAs)
                .HasForeignKey(d => d.UserAId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("conversations_user_a_id_fkey");

            entity.HasOne(d => d.UserB).WithMany(p => p.ConversationUserBs)
                .HasForeignKey(d => d.UserBId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("conversations_user_b_id_fkey");
        });

        modelBuilder.Entity<ExpenseShare>(entity =>
        {
            entity.HasKey(e => new { e.ExpenseId, e.MemberId }).HasName("expense_shares_pkey");

            entity.ToTable("expense_shares", tb => tb.HasComment("Phần phải chịu của từng thành viên, đã làm tròn xuống 1.000 đ (BR-62)."));

            entity.HasIndex(e => e.MemberId, "ix_expense_shares_member_id");

            entity.Property(e => e.ExpenseId).HasColumnName("expense_id");
            entity.Property(e => e.MemberId).HasColumnName("member_id");
            entity.Property(e => e.Amount).HasColumnName("amount");
            entity.Property(e => e.DaysStayed).HasColumnName("days_stayed");
            entity.Property(e => e.Percentage)
                .HasPrecision(5, 2)
                .HasColumnName("percentage");

            entity.HasOne(d => d.Expense).WithMany(p => p.ExpenseShares)
                .HasForeignKey(d => d.ExpenseId)
                .HasConstraintName("expense_shares_expense_id_fkey");

            entity.HasOne(d => d.Member).WithMany(p => p.ExpenseShares)
                .HasForeignKey(d => d.MemberId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("expense_shares_member_id_fkey");
        });

        modelBuilder.Entity<ExternalLog>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("external_logs_pkey");

            entity.ToTable("external_logs", tb => tb.HasComment("Mỗi lần gọi dịch vụ ngoài (Gemini, OpenRouteService, gửi email SMTP): đếm hạn mức ngày (NFR-12), log AI (FR-AI-04), lượt AI theo người/thiết bị/IP (BR-70). Giữ 180 ngày (NFR-14)."));

            entity.HasIndex(e => new { e.DeviceId, e.Feature, e.CreatedAt }, "ix_external_logs_device").HasFilter("(device_id IS NOT NULL)");

            entity.HasIndex(e => new { e.IpAddress, e.Feature, e.CreatedAt }, "ix_external_logs_ip").HasFilter("(ip_address IS NOT NULL)");

            entity.HasIndex(e => new { e.Provider, e.CreatedAt }, "ix_external_logs_provider");

            entity.HasIndex(e => new { e.QueryHash, e.CreatedAt }, "ix_external_logs_query_hash")
                .IsDescending(false, true)
                .HasFilter("((query_hash IS NOT NULL) AND success)");

            entity.HasIndex(e => new { e.UserId, e.Feature, e.CreatedAt }, "ix_external_logs_user").HasFilter("(user_id IS NOT NULL)");

            entity.Property(e => e.Id)
                .UseIdentityAlwaysColumn()
                .HasColumnName("id");
            entity.Property(e => e.CountedTowardQuota)
                .HasComment("false khi lỗi hoặc dùng lại kết quả cache (không trừ lượt - BR-73, BR-74).")
                .HasColumnName("counted_toward_quota");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.DeviceId)
                .HasMaxLength(100)
                .HasColumnName("device_id");
            entity.Property(e => e.ErrorCode)
                .HasMaxLength(100)
                .HasColumnName("error_code");
            entity.Property(e => e.Feature)
                .HasMaxLength(24)
                .HasColumnName("feature");
            entity.Property(e => e.InputTokens).HasColumnName("input_tokens");
            entity.Property(e => e.IpAddress)
                .HasMaxLength(45)
                .HasColumnName("ip_address");
            entity.Property(e => e.LatencyMs).HasColumnName("latency_ms");
            entity.Property(e => e.Model)
                .HasMaxLength(100)
                .HasColumnName("model");
            entity.Property(e => e.OutputTokens).HasColumnName("output_tokens");
            entity.Property(e => e.Provider)
                .HasMaxLength(20)
                .HasColumnName("provider");
            entity.Property(e => e.QueryHash)
                .HasMaxLength(64)
                .IsFixedLength()
                .HasComment("NlSearch: SHA-256 của câu đã chuẩn hóa. Cache BR-74 = dòng thành công mới nhất cùng query_hash trong 30 ngày; result là bộ lọc JSON.")
                .HasColumnName("query_hash");
            entity.Property(e => e.Result)
                .HasColumnType("jsonb")
                .HasColumnName("result");
            entity.Property(e => e.Success).HasColumnName("success");
            entity.Property(e => e.UserId).HasColumnName("user_id");

            entity.HasOne(d => d.User).WithMany(p => p.ExternalLogs)
                .HasForeignKey(d => d.UserId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("external_logs_user_id_fkey");
        });

        modelBuilder.Entity<Favorite>(entity =>
        {
            entity.HasKey(e => new { e.UserId, e.RoomId }).HasName("favorites_pkey");

            entity.ToTable("favorites", tb => tb.HasComment("Tin đã lưu, tối đa 200 (BR-37). Phòng đã xóa mềm hoặc ngừng hiển thị vẫn nằm trong danh sách với nhãn \"Không còn hiển thị\": khi đọc phải dùng IgnoreQueryFilters()."));

            entity.HasIndex(e => e.RoomId, "ix_favorites_room_id");

            entity.Property(e => e.UserId).HasColumnName("user_id");
            entity.Property(e => e.RoomId).HasColumnName("room_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");

            entity.HasOne(d => d.Room).WithMany(p => p.Favorites)
                .HasForeignKey(d => d.RoomId)
                .HasConstraintName("favorites_room_id_fkey");

            entity.HasOne(d => d.User).WithMany(p => p.Favorites)
                .HasForeignKey(d => d.UserId)
                .HasConstraintName("favorites_user_id_fkey");
        });

        modelBuilder.Entity<Invoice>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("invoices_pkey");

            entity.ToTable("invoices", tb => tb.HasComment("Hóa đơn tháng - BR-55 đến BR-58. paid_amount = tổng các khoản đã xác nhận. Dùng cột hệ thống xmin chống ghi đè đồng thời."));

            entity.HasIndex(e => new { e.Status, e.DueDate }, "ix_invoices_status_due");

            entity.HasIndex(e => new { e.TenancyId, e.Period }, "ux_invoices_one_per_period")
                .IsUnique()
                .HasFilter("((status)::text <> 'Cancelled'::text)");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuidv7()")
                .HasColumnName("id");
            entity.Property(e => e.CancelledAt).HasColumnName("cancelled_at");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.CreatedById).HasColumnName("created_by_id");
            entity.Property(e => e.DueDate).HasColumnName("due_date");
            entity.Property(e => e.Note)
                .HasMaxLength(1000)
                .HasColumnName("note");
            entity.Property(e => e.PaidAmount).HasColumnName("paid_amount");
            entity.Property(e => e.Period).HasColumnName("period");
            entity.Property(e => e.SentAt).HasColumnName("sent_at");
            entity.Property(e => e.Status)
                .HasMaxLength(16)
                .HasDefaultValueSql("'Draft'::character varying")
                .HasColumnName("status");
            entity.Property(e => e.TenancyId).HasColumnName("tenancy_id");
            entity.Property(e => e.TotalAmount).HasColumnName("total_amount");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.CreatedBy).WithMany(p => p.Invoices)
                .HasForeignKey(d => d.CreatedById)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("invoices_created_by_id_fkey");

            entity.HasOne(d => d.Tenancy).WithMany(p => p.Invoices)
                .HasForeignKey(d => d.TenancyId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("invoices_tenancy_id_fkey");
        });

        modelBuilder.Entity<InvoiceItem>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("invoice_items_pkey");

            entity.ToTable("invoice_items", tb => tb.HasComment("Dòng hóa đơn; đơn giá chép lúc lập, đổi giá sau không ảnh hưởng - BR-52, BR-56."));

            entity.HasIndex(e => e.InvoiceId, "ix_invoice_items_invoice_id");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuidv7()")
                .HasColumnName("id");
            entity.Property(e => e.Amount).HasColumnName("amount");
            entity.Property(e => e.CurrentReading).HasColumnName("current_reading");
            entity.Property(e => e.Description)
                .HasMaxLength(200)
                .HasColumnName("description");
            entity.Property(e => e.InvoiceId).HasColumnName("invoice_id");
            entity.Property(e => e.ItemType)
                .HasMaxLength(16)
                .HasColumnName("item_type");
            entity.Property(e => e.PreviousReading).HasColumnName("previous_reading");
            entity.Property(e => e.Quantity)
                .HasPrecision(12, 2)
                .HasColumnName("quantity");
            entity.Property(e => e.SortOrder).HasColumnName("sort_order");
            entity.Property(e => e.UnitPrice).HasColumnName("unit_price");

            entity.HasOne(d => d.Invoice).WithMany(p => p.InvoiceItems)
                .HasForeignKey(d => d.InvoiceId)
                .HasConstraintName("invoice_items_invoice_id_fkey");
        });

        modelBuilder.Entity<InvoicePayment>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("invoice_payments_pkey");

            entity.ToTable("invoice_payments", tb => tb.HasComment("Khoản thanh toán; \"Tôi đã chuyển khoản\" tạo dòng Pending, chỉ tính khi chủ trọ xác nhận - BR-58."));

            entity.HasIndex(e => new { e.InvoiceId, e.Status }, "ix_invoice_payments_invoice");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuidv7()")
                .HasColumnName("id");
            entity.Property(e => e.Amount).HasColumnName("amount");
            entity.Property(e => e.ConfirmedAt).HasColumnName("confirmed_at");
            entity.Property(e => e.ConfirmedById).HasColumnName("confirmed_by_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.InvoiceId).HasColumnName("invoice_id");
            entity.Property(e => e.Method)
                .HasMaxLength(16)
                .HasColumnName("method");
            entity.Property(e => e.PayerMemberId).HasColumnName("payer_member_id");
            entity.Property(e => e.ProofImageUrl)
                .HasMaxLength(500)
                .HasColumnName("proof_image_url");
            entity.Property(e => e.Status)
                .HasMaxLength(16)
                .HasDefaultValueSql("'Pending'::character varying")
                .HasColumnName("status");

            entity.HasOne(d => d.ConfirmedBy).WithMany(p => p.InvoicePayments)
                .HasForeignKey(d => d.ConfirmedById)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("invoice_payments_confirmed_by_id_fkey");

            entity.HasOne(d => d.Invoice).WithMany(p => p.InvoicePayments)
                .HasForeignKey(d => d.InvoiceId)
                .HasConstraintName("invoice_payments_invoice_id_fkey");

            entity.HasOne(d => d.PayerMember).WithMany(p => p.InvoicePayments)
                .HasForeignKey(d => d.PayerMemberId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("invoice_payments_payer_member_id_fkey");
        });

        modelBuilder.Entity<Message>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("messages_pkey");

            entity.ToTable("messages", tb => tb.HasComment("Tin nhắn; khóa bigint tự tăng để phân trang theo thứ tự - BR-31. sender_id null = tin nhắn hệ thống."));

            entity.HasIndex(e => new { e.ConversationId, e.Id }, "ix_messages_conversation").IsDescending(false, true);

            entity.Property(e => e.Id)
                .UseIdentityAlwaysColumn()
                .HasColumnName("id");
            entity.Property(e => e.Content)
                .HasMaxLength(2000)
                .HasColumnName("content");
            entity.Property(e => e.ConversationId).HasColumnName("conversation_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.DeletedAt).HasColumnName("deleted_at");
            entity.Property(e => e.ImageUrls)
                .HasDefaultValueSql("'{}'::text[]")
                .HasColumnName("image_urls");
            entity.Property(e => e.SenderId).HasColumnName("sender_id");
            entity.Property(e => e.Type)
                .HasMaxLength(16)
                .HasDefaultValueSql("'Text'::character varying")
                .HasColumnName("type");

            entity.HasOne(d => d.Conversation).WithMany(p => p.Messages)
                .HasForeignKey(d => d.ConversationId)
                .HasConstraintName("messages_conversation_id_fkey");

            entity.HasOne(d => d.Sender).WithMany(p => p.Messages)
                .HasForeignKey(d => d.SenderId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("messages_sender_id_fkey");
        });

        modelBuilder.Entity<MeterReading>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("meter_readings_pkey");

            entity.ToTable("meter_readings", tb => tb.HasComment("Chỉ số đồng hồ theo kỳ - BR-54. Chỉ số người thuê gửi (PendingConfirmation) chỉ dùng sau khi chủ trọ xác nhận."));

            entity.HasIndex(e => e.TenancyId, "ux_meter_readings_initial")
                .IsUnique()
                .HasFilter("is_initial");

            entity.HasIndex(e => new { e.TenancyId, e.Period }, "ux_meter_readings_period")
                .IsUnique()
                .HasFilter("(NOT is_initial)");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuidv7()")
                .HasColumnName("id");
            entity.Property(e => e.AiExtracted).HasColumnName("ai_extracted");
            entity.Property(e => e.ConfirmedAt).HasColumnName("confirmed_at");
            entity.Property(e => e.ConfirmedById).HasColumnName("confirmed_by_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.ElectricityNewStart).HasColumnName("electricity_new_start");
            entity.Property(e => e.ElectricityOldFinal)
                .HasComment("Có giá trị khi thay đồng hồ điện trong kỳ. Tiêu thụ = (electricity_old_final - chỉ số kỳ trước) + (electricity_reading - electricity_new_start). Không thay thì = electricity_reading - chỉ số kỳ trước. Nước tính tương tự.")
                .HasColumnName("electricity_old_final");
            entity.Property(e => e.ElectricityReading).HasColumnName("electricity_reading");
            entity.Property(e => e.IsInitial).HasColumnName("is_initial");
            entity.Property(e => e.Period)
                .HasComment("Ngày đầu tháng của kỳ (YYYY-MM-01). Với chỉ số đầu (is_initial) là tháng bắt đầu thuê.")
                .HasColumnName("period");
            entity.Property(e => e.PhotoUrl)
                .HasMaxLength(500)
                .HasColumnName("photo_url");
            entity.Property(e => e.Status)
                .HasMaxLength(24)
                .HasColumnName("status");
            entity.Property(e => e.SubmittedById).HasColumnName("submitted_by_id");
            entity.Property(e => e.TenancyId).HasColumnName("tenancy_id");
            entity.Property(e => e.WaterNewStart).HasColumnName("water_new_start");
            entity.Property(e => e.WaterOldFinal).HasColumnName("water_old_final");
            entity.Property(e => e.WaterReading).HasColumnName("water_reading");

            entity.HasOne(d => d.ConfirmedBy).WithMany(p => p.MeterReadingConfirmedBies)
                .HasForeignKey(d => d.ConfirmedById)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("meter_readings_confirmed_by_id_fkey");

            entity.HasOne(d => d.SubmittedBy).WithMany(p => p.MeterReadingSubmittedBies)
                .HasForeignKey(d => d.SubmittedById)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("meter_readings_submitted_by_id_fkey");

            entity.HasOne(d => d.Tenancy).WithOne(p => p.MeterReading)
                .HasForeignKey<MeterReading>(d => d.TenancyId)
                .HasConstraintName("meter_readings_tenancy_id_fkey");
        });

        modelBuilder.Entity<Notification>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("notifications_pkey");

            entity.ToTable("notifications", tb => tb.HasComment("Thông báo trong app, giữ 90 ngày - BR-38. data: JSON để mở đúng màn hình."));

            entity.HasIndex(e => e.CreatedAt, "ix_notifications_created_at");

            entity.HasIndex(e => new { e.UserId, e.CreatedAt }, "ix_notifications_user").IsDescending(false, true);

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuidv7()")
                .HasColumnName("id");
            entity.Property(e => e.Body)
                .HasMaxLength(1000)
                .HasColumnName("body");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.Data)
                .HasColumnType("jsonb")
                .HasColumnName("data");
            entity.Property(e => e.ReadAt).HasColumnName("read_at");
            entity.Property(e => e.Title)
                .HasMaxLength(200)
                .HasColumnName("title");
            entity.Property(e => e.Type)
                .HasMaxLength(50)
                .HasColumnName("type");
            entity.Property(e => e.UserId).HasColumnName("user_id");

            entity.HasOne(d => d.User).WithMany(p => p.Notifications)
                .HasForeignKey(d => d.UserId)
                .HasConstraintName("notifications_user_id_fkey");
        });

        modelBuilder.Entity<OtpCode>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("otp_codes_pkey");

            entity.ToTable("otp_codes", tb => tb.HasComment("Mỗi dòng là một lần gửi OTP qua email. Mã 6 số, lưu dạng băm, hiệu lực 1 phút; chỉ mã mới nhất có hiệu lực. Gửi lại cách nhau tối thiểu 60 giây."));

            entity.HasIndex(e => new { e.Email, e.Purpose, e.CreatedAt }, "ix_otp_codes_email");

            entity.HasIndex(e => new { e.RequestIp, e.CreatedAt }, "ix_otp_codes_request_ip");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuidv7()")
                .HasColumnName("id");
            entity.Property(e => e.CodeHash)
                .HasMaxLength(256)
                .HasColumnName("code_hash");
            entity.Property(e => e.ConsumedAt).HasColumnName("consumed_at");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.Email)
                .HasColumnType("citext")
                .HasColumnName("email");
            entity.Property(e => e.ExpiresAt).HasColumnName("expires_at");
            entity.Property(e => e.FailedAttempts)
                .HasComment("Nhập sai mã này 5 lần thì mã hết hiệu lực, phải gửi lại.")
                .HasColumnName("failed_attempts");
            entity.Property(e => e.LockedAt)
                .HasComment("Gửi 5 lần mà chưa xác minh: email bị khóa gửi OTP 24 giờ tính từ mốc này (đăng ký: bản ghi chưa xác minh bị xóa). Job dọn OTP xóa dòng có coalesce(locked_at, created_at) quá 24 giờ.")
                .HasColumnName("locked_at");
            entity.Property(e => e.Purpose)
                .HasMaxLength(16)
                .HasColumnName("purpose");
            entity.Property(e => e.RequestIp)
                .HasMaxLength(45)
                .HasColumnName("request_ip");
            entity.Property(e => e.UserId)
                .HasComment("SET NULL khi tài khoản bị xóa: dòng OTP phải còn để đếm số lần gửi và giữ mốc khóa 24 giờ.")
                .HasColumnName("user_id");

            entity.HasOne(d => d.User).WithMany(p => p.OtpCodes)
                .HasForeignKey(d => d.UserId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("otp_codes_user_id_fkey");
        });

        modelBuilder.Entity<PaymentWebhookLog>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("payment_webhook_logs_pkey");

            entity.ToTable("payment_webhook_logs", tb => tb.HasComment("Mọi webhook SePay, kể cả giao dịch không khớp đơn, để đối soát - BR-93, BR-94."));

            entity.HasIndex(e => e.MatchedOrderId, "ix_payment_webhook_logs_matched_order_id");

            entity.HasIndex(e => new { e.Provider, e.ProviderTransactionId }, "ux_payment_webhook_logs_transaction").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuidv7()")
                .HasColumnName("id");
            entity.Property(e => e.Amount).HasColumnName("amount");
            entity.Property(e => e.Content)
                .HasMaxLength(500)
                .HasColumnName("content");
            entity.Property(e => e.MatchedOrderId).HasColumnName("matched_order_id");
            entity.Property(e => e.Provider)
                .HasMaxLength(20)
                .HasDefaultValueSql("'SePay'::character varying")
                .HasColumnName("provider");
            entity.Property(e => e.ProviderTransactionId)
                .HasMaxLength(100)
                .HasColumnName("provider_transaction_id");
            entity.Property(e => e.RawPayload)
                .HasColumnType("jsonb")
                .HasColumnName("raw_payload");
            entity.Property(e => e.ReceivedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("received_at");
            entity.Property(e => e.ReferenceCode)
                .HasMaxLength(100)
                .HasColumnName("reference_code");
            entity.Property(e => e.Result)
                .HasMaxLength(16)
                .HasColumnName("result");
            entity.Property(e => e.TransactionAt).HasColumnName("transaction_at");

            entity.HasOne(d => d.MatchedOrder).WithMany(p => p.PaymentWebhookLogs)
                .HasForeignKey(d => d.MatchedOrderId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("payment_webhook_logs_matched_order_id_fkey");
        });

        modelBuilder.Entity<Property>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("properties_pkey");

            entity.ToTable("properties", tb => tb.HasComment("Dãy trọ: địa chỉ, vị trí và bảng giá dịch vụ dùng chung cho mọi phòng - BR-13, BR-16."));

            entity.HasIndex(e => e.LandlordId, "ix_properties_landlord_id");

            entity.HasIndex(e => e.Location, "ix_properties_location").HasMethod("gist");

            entity.HasIndex(e => e.WardId, "ix_properties_ward_id");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuidv7()")
                .HasColumnName("id");
            entity.Property(e => e.AddressLine)
                .HasMaxLength(255)
                .HasColumnName("address_line");
            entity.Property(e => e.AllowPets).HasColumnName("allow_pets");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.CurfewTime)
                .HasComment("Giờ đóng cửa; null = giờ giấc tự do.")
                .HasColumnName("curfew_time");
            entity.Property(e => e.DeletedAt).HasColumnName("deleted_at");
            entity.Property(e => e.ElectricityPrice).HasColumnName("electricity_price");
            entity.Property(e => e.InternetBillingType)
                .HasMaxLength(16)
                .HasColumnName("internet_billing_type");
            entity.Property(e => e.InternetFee).HasColumnName("internet_fee");
            entity.Property(e => e.LandlordId).HasColumnName("landlord_id");
            entity.Property(e => e.Location)
                .HasColumnType("geography(Point,4326)")
                .HasColumnName("location");
            entity.Property(e => e.Name)
                .HasMaxLength(150)
                .HasColumnName("name");
            entity.Property(e => e.ParkingBillingType)
                .HasMaxLength(16)
                .HasColumnName("parking_billing_type");
            entity.Property(e => e.ParkingFee).HasColumnName("parking_fee");
            entity.Property(e => e.SharedWithLandlord).HasColumnName("shared_with_landlord");
            entity.Property(e => e.TrashBillingType)
                .HasMaxLength(16)
                .HasColumnName("trash_billing_type");
            entity.Property(e => e.TrashFee).HasColumnName("trash_fee");
            entity.Property(e => e.TravelTimesComputedAt)
                .HasComment("null = chưa tính xong thời gian đi đến trường; giao diện tạm dùng khoảng cách chim bay - BR-24.")
                .HasColumnName("travel_times_computed_at");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
            entity.Property(e => e.WardId).HasColumnName("ward_id");
            entity.Property(e => e.WaterBillingType)
                .HasMaxLength(16)
                .HasColumnName("water_billing_type");
            entity.Property(e => e.WaterPrice).HasColumnName("water_price");

            entity.HasOne(d => d.Landlord).WithMany(p => p.Properties)
                .HasForeignKey(d => d.LandlordId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("properties_landlord_id_fkey");

            entity.HasOne(d => d.Ward).WithMany(p => p.Properties)
                .HasForeignKey(d => d.WardId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("properties_ward_id_fkey");
        });

        modelBuilder.Entity<PropertyCampusTravel>(entity =>
        {
            entity.HasKey(e => new { e.PropertyId, e.CampusId }).HasName("property_campus_travel_pkey");

            entity.ToTable("property_campus_travel", tb => tb.HasComment("Thời gian đi từ dãy trọ đến các cơ sở trường trong 10 km, tính sẵn bằng OpenRouteService - BR-22."));

            entity.HasIndex(e => new { e.CampusId, e.StraightLineMeters }, "ix_property_campus_travel_distance");

            entity.HasIndex(e => new { e.CampusId, e.MotorbikeSeconds }, "ix_property_campus_travel_motorbike");

            entity.Property(e => e.PropertyId).HasColumnName("property_id");
            entity.Property(e => e.CampusId).HasColumnName("campus_id");
            entity.Property(e => e.BikeSeconds).HasColumnName("bike_seconds");
            entity.Property(e => e.ComputedAt).HasColumnName("computed_at");
            entity.Property(e => e.MotorbikeSeconds)
                .HasComment("Lấy từ profile ô tô của OpenRouteService làm giá trị gần đúng.")
                .HasColumnName("motorbike_seconds");
            entity.Property(e => e.RoadDistanceMeters).HasColumnName("road_distance_meters");
            entity.Property(e => e.StraightLineMeters).HasColumnName("straight_line_meters");
            entity.Property(e => e.WalkSeconds).HasColumnName("walk_seconds");

            entity.HasOne(d => d.Campus).WithMany(p => p.PropertyCampusTravels)
                .HasForeignKey(d => d.CampusId)
                .HasConstraintName("property_campus_travel_campus_id_fkey");

            entity.HasOne(d => d.Property).WithMany(p => p.PropertyCampusTravels)
                .HasForeignKey(d => d.PropertyId)
                .HasConstraintName("property_campus_travel_property_id_fkey");
        });

        modelBuilder.Entity<RefreshToken>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("refresh_tokens_pkey");

            entity.ToTable("refresh_tokens", tb => tb.HasComment("Phiên đăng nhập của từng thiết bị: refresh token 30 ngày, xoay vòng mỗi lần dùng (BR-06), kèm token FCM để gửi thông báo đẩy."));

            entity.HasIndex(e => e.UserId, "ix_refresh_tokens_user_id").HasFilter("(revoked_at IS NULL)");

            entity.HasIndex(e => e.TokenHash, "refresh_tokens_token_hash_key").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuidv7()")
                .HasColumnName("id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.CreatedByIp)
                .HasMaxLength(45)
                .HasColumnName("created_by_ip");
            entity.Property(e => e.DeviceInfo)
                .HasMaxLength(200)
                .HasColumnName("device_info");
            entity.Property(e => e.ExpiresAt).HasColumnName("expires_at");
            entity.Property(e => e.FcmToken)
                .HasMaxLength(512)
                .HasComment("Khi xoay vòng token phải chép fcm_token sang dòng mới. Chỉ gửi đẩy tới dòng chưa thu hồi và chưa hết hạn.")
                .HasColumnName("fcm_token");
            entity.Property(e => e.Platform)
                .HasMaxLength(16)
                .HasColumnName("platform");
            entity.Property(e => e.ReplacedByTokenId).HasColumnName("replaced_by_token_id");
            entity.Property(e => e.RevokedAt).HasColumnName("revoked_at");
            entity.Property(e => e.TokenHash)
                .HasMaxLength(128)
                .HasColumnName("token_hash");
            entity.Property(e => e.UserId).HasColumnName("user_id");

            entity.HasOne(d => d.User).WithMany(p => p.RefreshTokens)
                .HasForeignKey(d => d.UserId)
                .HasConstraintName("refresh_tokens_user_id_fkey");
        });

        modelBuilder.Entity<Report>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("reports_pkey");

            entity.ToTable("reports", tb => tb.HasComment("Báo cáo vi phạm - BR-36. target_id là uuid, hoặc số với tin nhắn."));

            entity.HasIndex(e => new { e.Status, e.CreatedAt }, "ix_reports_status");

            entity.HasIndex(e => new { e.TargetType, e.TargetId, e.Status }, "ix_reports_target");

            entity.HasIndex(e => new { e.ReporterId, e.TargetType, e.TargetId }, "ux_reports_one_open_per_reporter")
                .IsUnique()
                .HasFilter("((status)::text = 'Open'::text)");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuidv7()")
                .HasColumnName("id");
            entity.Property(e => e.Action)
                .HasMaxLength(16)
                .HasColumnName("action");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.Description)
                .HasMaxLength(1000)
                .HasColumnName("description");
            entity.Property(e => e.HandledAt).HasColumnName("handled_at");
            entity.Property(e => e.HandledById).HasColumnName("handled_by_id");
            entity.Property(e => e.HandlerNote)
                .HasMaxLength(1000)
                .HasColumnName("handler_note");
            entity.Property(e => e.Reason)
                .HasMaxLength(20)
                .HasColumnName("reason");
            entity.Property(e => e.ReporterId).HasColumnName("reporter_id");
            entity.Property(e => e.Status)
                .HasMaxLength(16)
                .HasDefaultValueSql("'Open'::character varying")
                .HasColumnName("status");
            entity.Property(e => e.TargetId)
                .HasMaxLength(64)
                .HasColumnName("target_id");
            entity.Property(e => e.TargetType)
                .HasMaxLength(20)
                .HasColumnName("target_type");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.HandledBy).WithMany(p => p.ReportHandledBies)
                .HasForeignKey(d => d.HandledById)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("reports_handled_by_id_fkey");

            entity.HasOne(d => d.Reporter).WithMany(p => p.ReportReporters)
                .HasForeignKey(d => d.ReporterId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("reports_reporter_id_fkey");
        });

        modelBuilder.Entity<Review>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("reviews_pkey");

            entity.ToTable("reviews", tb => tb.HasComment("Đánh giá phòng - BR-34, BR-35. Sửa được trong 7 ngày kể từ created_at; chủ trọ trả lời một lần; chỉ Admin ẩn."));

            entity.HasIndex(e => e.ReviewerId, "ix_reviews_reviewer_id");

            entity.HasIndex(e => new { e.RoomId, e.ReviewerId }, "ux_reviews_room_reviewer").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuidv7()")
                .HasColumnName("id");
            entity.Property(e => e.Comment)
                .HasMaxLength(1000)
                .HasColumnName("comment");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.HiddenReason)
                .HasMaxLength(500)
                .HasColumnName("hidden_reason");
            entity.Property(e => e.IsHidden).HasColumnName("is_hidden");
            entity.Property(e => e.LandlordRepliedAt).HasColumnName("landlord_replied_at");
            entity.Property(e => e.LandlordReply)
                .HasMaxLength(1000)
                .HasColumnName("landlord_reply");
            entity.Property(e => e.Rating).HasColumnName("rating");
            entity.Property(e => e.ReviewerId).HasColumnName("reviewer_id");
            entity.Property(e => e.RoomId).HasColumnName("room_id");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.Reviewer).WithMany(p => p.Reviews)
                .HasForeignKey(d => d.ReviewerId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("reviews_reviewer_id_fkey");

            entity.HasOne(d => d.Room).WithMany(p => p.Reviews)
                .HasForeignKey(d => d.RoomId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("reviews_room_id_fkey");
        });

        modelBuilder.Entity<Room>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("rooms_pkey");

            entity.ToTable("rooms", tb => tb.HasComment("Phòng, đồng thời là một tin đăng. Không có trạng thái Nháp: bản nháp nằm ở client, phòng chỉ được tạo khi gửi duyệt nên mọi CHECK của BR-12 áp dụng ngay."));

            entity.HasIndex(e => e.AmenityIds, "ix_rooms_amenity_ids").HasMethod("gin");

            entity.HasIndex(e => e.BoostEndsAt, "ix_rooms_boost_ends_at").HasFilter("(boost_ends_at IS NOT NULL)");

            entity.HasIndex(e => e.LastConfirmedAt, "ix_rooms_last_confirmed_at").HasFilter("(((approval_status)::text = 'Approved'::text) AND (deleted_at IS NULL))");

            entity.HasIndex(e => e.PropertyId, "ix_rooms_property_id");

            entity.HasIndex(e => new { e.ApprovalStatus, e.Status, e.MonthlyRent }, "ix_rooms_searchable").HasFilter("(deleted_at IS NULL)");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuidv7()")
                .HasColumnName("id");
            entity.Property(e => e.AmenityIds)
                .HasDefaultValueSql("'{}'::integer[]")
                .HasComment("Id trong bảng amenities (không có khóa ngoại; amenities chỉ ẩn, không xóa).")
                .HasColumnName("amenity_ids");
            entity.Property(e => e.ApprovalStatus)
                .HasMaxLength(16)
                .HasDefaultValueSql("'PendingReview'::character varying")
                .HasColumnName("approval_status");
            entity.Property(e => e.ApprovedSnapshot)
                .HasComment("Bản đã duyệt gần nhất (JSON) để Admin so sánh khi tin bị sửa - FR-ADM-04.")
                .HasColumnType("jsonb")
                .HasColumnName("approved_snapshot");
            entity.Property(e => e.AreaM2)
                .HasPrecision(5, 1)
                .HasColumnName("area_m2");
            entity.Property(e => e.AvailableFrom).HasColumnName("available_from");
            entity.Property(e => e.BoostEndsAt).HasColumnName("boost_ends_at");
            entity.Property(e => e.BoostStartedAt)
                .HasComment("Thời điểm bắt đầu đẩy gần nhất (xếp thứ tự tin nổi bật); mua thêm khi đang đẩy thì chỉ cộng boost_ends_at - BR-91, BR-92.")
                .HasColumnName("boost_started_at");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.DeletedAt).HasColumnName("deleted_at");
            entity.Property(e => e.Deposit).HasColumnName("deposit");
            entity.Property(e => e.Description)
                .HasMaxLength(3000)
                .HasColumnName("description");
            entity.Property(e => e.Floor).HasColumnName("floor");
            entity.Property(e => e.GenderRestriction)
                .HasMaxLength(16)
                .HasColumnName("gender_restriction");
            entity.Property(e => e.Images)
                .HasComment("Mảng JSON [{\"publicId\": \"...\", \"url\": \"...\"}] theo thứ tự hiển thị; phần tử đầu tiên là ảnh bìa. 3-15 ảnh - BR-12.")
                .HasColumnType("jsonb")
                .HasColumnName("images");
            entity.Property(e => e.LastConfirmedAt)
                .HasDefaultValueSql("now()")
                .HasComment("Lần cuối chủ trọ cập nhật hoặc xác nhận còn trống; nhắc sau 30 ngày, ẩn sau 45 ngày - BR-15.")
                .HasColumnName("last_confirmed_at");
            entity.Property(e => e.MaxOccupants).HasColumnName("max_occupants");
            entity.Property(e => e.MonthlyRent).HasColumnName("monthly_rent");
            entity.Property(e => e.PropertyId).HasColumnName("property_id");
            entity.Property(e => e.RatingAverage)
                .HasPrecision(2, 1)
                .HasComment("Điểm trung bình các đánh giá đang hiển thị (cache để sắp xếp) - BR-35.")
                .HasColumnName("rating_average");
            entity.Property(e => e.RatingCount).HasColumnName("rating_count");
            entity.Property(e => e.RejectionNote)
                .HasMaxLength(1000)
                .HasColumnName("rejection_note");
            entity.Property(e => e.RejectionReasons)
                .HasDefaultValueSql("'{}'::text[]")
                .HasColumnName("rejection_reasons");
            entity.Property(e => e.ReviewedAt).HasColumnName("reviewed_at");
            entity.Property(e => e.ReviewedById).HasColumnName("reviewed_by_id");
            entity.Property(e => e.RoomCode)
                .HasMaxLength(20)
                .HasColumnName("room_code");
            entity.Property(e => e.RoomType)
                .HasMaxLength(16)
                .HasColumnName("room_type");
            entity.Property(e => e.Status)
                .HasMaxLength(16)
                .HasDefaultValueSql("'Available'::character varying")
                .HasColumnName("status");
            entity.Property(e => e.SubmittedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("submitted_at");
            entity.Property(e => e.Title)
                .HasMaxLength(100)
                .HasColumnName("title");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.Property).WithMany(p => p.Rooms)
                .HasForeignKey(d => d.PropertyId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("rooms_property_id_fkey");

            entity.HasOne(d => d.ReviewedBy).WithMany(p => p.Rooms)
                .HasForeignKey(d => d.ReviewedById)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("rooms_reviewed_by_id_fkey");
        });

        modelBuilder.Entity<RoomEvent>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("room_events_pkey");

            entity.ToTable("room_events", tb => tb.HasComment("Lượt xem và lượt bấm Hiện số (BR-25, BR-26, FR-LIST-08, FR-SRCH-10). Job xóa dòng quá 30 ngày."));

            entity.HasIndex(e => new { e.RoomId, e.EventType, e.CreatedAt }, "ix_room_events_room");

            entity.HasIndex(e => new { e.ViewerKey, e.CreatedAt }, "ix_room_events_viewer").IsDescending(false, true);

            entity.Property(e => e.Id)
                .UseIdentityAlwaysColumn()
                .HasColumnName("id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.EventType)
                .HasMaxLength(16)
                .HasColumnName("event_type");
            entity.Property(e => e.RoomId).HasColumnName("room_id");
            entity.Property(e => e.ViewerKey)
                .HasMaxLength(80)
                .HasComment("\"u:{userId}\" hoặc \"d:{deviceId}\" với Khách. Chỉ thêm View khi người này chưa có View cho phòng trong 24 giờ qua; chủ trọ xem tin của mình không thêm.")
                .HasColumnName("viewer_key");

            entity.HasOne(d => d.Room).WithMany(p => p.RoomEvents)
                .HasForeignKey(d => d.RoomId)
                .HasConstraintName("room_events_room_id_fkey");
        });

        modelBuilder.Entity<RoommateProfile>(entity =>
        {
            entity.HasKey(e => e.UserId).HasName("roommate_profiles_pkey");

            entity.ToTable("roommate_profiles", tb => tb.HasComment("Hồ sơ tìm bạn ở ghép, mỗi người một hồ sơ - BR-40 đến BR-43."));

            entity.HasIndex(e => e.CampusId, "ix_roommate_profiles_campus_id");

            entity.HasIndex(e => e.ProvinceCode, "ix_roommate_profiles_matching").HasFilter("(is_active AND (suspended_at IS NULL))");

            entity.HasIndex(e => e.UpdatedAt, "ix_roommate_profiles_stale").HasFilter("is_active");

            entity.HasIndex(e => e.PreferredWardIds, "ix_roommate_profiles_wards").HasMethod("gin");

            entity.Property(e => e.UserId)
                .ValueGeneratedNever()
                .HasColumnName("user_id");
            entity.Property(e => e.AcceptsPet).HasColumnName("accepts_pet");
            entity.Property(e => e.Bio)
                .HasMaxLength(1000)
                .HasColumnName("bio");
            entity.Property(e => e.BudgetMax).HasColumnName("budget_max");
            entity.Property(e => e.BudgetMin).HasColumnName("budget_min");
            entity.Property(e => e.CampusId).HasColumnName("campus_id");
            entity.Property(e => e.Cleanliness).HasColumnName("cleanliness");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.DeactivatedAt).HasColumnName("deactivated_at");
            entity.Property(e => e.GuestFrequency)
                .HasMaxLength(16)
                .HasColumnName("guest_frequency");
            entity.Property(e => e.HasPet).HasColumnName("has_pet");
            entity.Property(e => e.HasRoom).HasColumnName("has_room");
            entity.Property(e => e.IsActive)
                .HasComment("Công tắc người dùng tự bật tắt (FR-RM-02); tự tắt khi 60 ngày không cập nhật (BR-41).")
                .HasColumnName("is_active");
            entity.Property(e => e.MoveInDate).HasColumnName("move_in_date");
            entity.Property(e => e.NoiseTolerance).HasColumnName("noise_tolerance");
            entity.Property(e => e.PreferredGender)
                .HasMaxLength(16)
                .HasColumnName("preferred_gender");
            entity.Property(e => e.PreferredWardIds)
                .HasDefaultValueSql("'{}'::integer[]")
                .HasComment("Id xã/phường mong muốn, tối đa 5.")
                .HasColumnName("preferred_ward_ids");
            entity.Property(e => e.ProvinceCode)
                .HasMaxLength(10)
                .HasComment("Mã tỉnh (wards.province_code), dùng cho lọc cứng (c) của BR-42.")
                .HasColumnName("province_code");
            entity.Property(e => e.RoomId).HasColumnName("room_id");
            entity.Property(e => e.SleepSchedule)
                .HasMaxLength(16)
                .HasColumnName("sleep_schedule");
            entity.Property(e => e.Smokes).HasColumnName("smokes");
            entity.Property(e => e.SuspendedAt)
                .HasComment("Tạm ẩn do 5 người báo cáo (BR-36), chỉ Admin gỡ. Gợi ý chỉ lấy hồ sơ is_active AND suspended_at IS NULL.")
                .HasColumnName("suspended_at");
            entity.Property(e => e.TenancyId).HasColumnName("tenancy_id");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.Campus).WithMany(p => p.RoommateProfiles)
                .HasForeignKey(d => d.CampusId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("roommate_profiles_campus_id_fkey");

            entity.HasOne(d => d.Room).WithMany(p => p.RoommateProfiles)
                .HasForeignKey(d => d.RoomId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("roommate_profiles_room_id_fkey");

            entity.HasOne(d => d.Tenancy).WithMany(p => p.RoommateProfiles)
                .HasForeignKey(d => d.TenancyId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("roommate_profiles_tenancy_id_fkey");

            entity.HasOne(d => d.User).WithOne(p => p.RoommateProfile)
                .HasForeignKey<RoommateProfile>(d => d.UserId)
                .HasConstraintName("roommate_profiles_user_id_fkey");
        });

        modelBuilder.Entity<SharedExpense>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("shared_expenses_pkey");

            entity.ToTable("shared_expenses", tb => tb.HasComment("Expense: chi tiêu chung hoặc chia hóa đơn tiền phòng (BR-60 đến BR-63). Settlement: một thành viên trả nợ cho thành viên khác (BR-65), có đúng một dòng expense_shares là người nhận. Số dư (BR-64) = tổng amount mình là người trả - tổng phần mình chịu, chỉ tính dòng Confirmed chưa xóa. Lịch sử sửa/xóa ghi vào audit_logs (BR-66)."));

            entity.HasIndex(e => e.TenancyId, "ix_shared_expenses_pending").HasFilter("((status)::text = 'Pending'::text)");

            entity.HasIndex(e => new { e.TenancyId, e.ExpenseDate }, "ix_shared_expenses_tenancy");

            entity.HasIndex(e => e.InvoiceId, "ux_shared_expenses_one_per_invoice")
                .IsUnique()
                .HasFilter("((invoice_id IS NOT NULL) AND (deleted_at IS NULL))");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuidv7()")
                .HasColumnName("id");
            entity.Property(e => e.Amount).HasColumnName("amount");
            entity.Property(e => e.Category)
                .HasMaxLength(16)
                .HasColumnName("category");
            entity.Property(e => e.ConfirmedAt).HasColumnName("confirmed_at");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.CreatedById).HasColumnName("created_by_id");
            entity.Property(e => e.DeletedAt).HasColumnName("deleted_at");
            entity.Property(e => e.ExpenseDate).HasColumnName("expense_date");
            entity.Property(e => e.InvoiceId).HasColumnName("invoice_id");
            entity.Property(e => e.Kind)
                .HasMaxLength(16)
                .HasColumnName("kind");
            entity.Property(e => e.LastRemindedAt).HasColumnName("last_reminded_at");
            entity.Property(e => e.Note)
                .HasMaxLength(300)
                .HasColumnName("note");
            entity.Property(e => e.PaidByMemberId).HasColumnName("paid_by_member_id");
            entity.Property(e => e.ReceiptUrl)
                .HasMaxLength(500)
                .HasColumnName("receipt_url");
            entity.Property(e => e.SplitType)
                .HasMaxLength(16)
                .HasColumnName("split_type");
            entity.Property(e => e.Status)
                .HasMaxLength(16)
                .HasColumnName("status");
            entity.Property(e => e.TenancyId).HasColumnName("tenancy_id");
            entity.Property(e => e.Title)
                .HasMaxLength(150)
                .HasColumnName("title");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.CreatedBy).WithMany(p => p.SharedExpenses)
                .HasForeignKey(d => d.CreatedById)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("shared_expenses_created_by_id_fkey");

            entity.HasOne(d => d.Invoice).WithOne(p => p.SharedExpense)
                .HasForeignKey<SharedExpense>(d => d.InvoiceId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("shared_expenses_invoice_id_fkey");

            entity.HasOne(d => d.PaidByMember).WithMany(p => p.SharedExpenses)
                .HasForeignKey(d => d.PaidByMemberId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("shared_expenses_paid_by_member_id_fkey");

            entity.HasOne(d => d.Tenancy).WithMany(p => p.SharedExpenses)
                .HasForeignKey(d => d.TenancyId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("shared_expenses_tenancy_id_fkey");
        });

        modelBuilder.Entity<Tenancy>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("tenancies_pkey");

            entity.ToTable("tenancies", tb => tb.HasComment("Lượt thuê. room_id null = phòng tự quản (BR-59). Tiền thuê, tiền cọc chép từ phòng lúc tạo (BR-52). Chuyển sang Ended thì trigger tự cho mọi thành viên rời phòng."));

            entity.HasIndex(e => new { e.LandlordId, e.Status }, "ix_tenancies_landlord");

            entity.HasIndex(e => e.InviteCode, "ux_tenancies_invite_code")
                .IsUnique()
                .HasFilter("(invite_code IS NOT NULL)");

            entity.HasIndex(e => e.RoomId, "ux_tenancies_one_active_per_room")
                .IsUnique()
                .HasFilter("(((status)::text = 'Active'::text) AND (room_id IS NOT NULL))");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuidv7()")
                .HasColumnName("id");
            entity.Property(e => e.AddressText)
                .HasMaxLength(300)
                .HasColumnName("address_text");
            entity.Property(e => e.BillingDay).HasColumnName("billing_day");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.CreatedById).HasColumnName("created_by_id");
            entity.Property(e => e.Deposit).HasColumnName("deposit");
            entity.Property(e => e.DisplayName)
                .HasMaxLength(150)
                .HasColumnName("display_name");
            entity.Property(e => e.EndDate).HasColumnName("end_date");
            entity.Property(e => e.InviteCode)
                .HasMaxLength(6)
                .IsFixedLength()
                .HasComment("Mã mời 6 ký tự, hiệu lực 48 giờ - BR-51.")
                .HasColumnName("invite_code");
            entity.Property(e => e.InviteCodeExpiresAt).HasColumnName("invite_code_expires_at");
            entity.Property(e => e.LandlordId).HasColumnName("landlord_id");
            entity.Property(e => e.MonthlyRent).HasColumnName("monthly_rent");
            entity.Property(e => e.PaymentDueDays)
                .HasDefaultValue((short)5)
                .HasColumnName("payment_due_days");
            entity.Property(e => e.RoomId).HasColumnName("room_id");
            entity.Property(e => e.StartDate).HasColumnName("start_date");
            entity.Property(e => e.Status)
                .HasMaxLength(16)
                .HasDefaultValueSql("'Active'::character varying")
                .HasColumnName("status");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.CreatedBy).WithMany(p => p.TenancyCreatedBies)
                .HasForeignKey(d => d.CreatedById)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("tenancies_created_by_id_fkey");

            entity.HasOne(d => d.Landlord).WithMany(p => p.TenancyLandlords)
                .HasForeignKey(d => d.LandlordId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("tenancies_landlord_id_fkey");

            entity.HasOne(d => d.Room).WithOne(p => p.Tenancy)
                .HasForeignKey<Tenancy>(d => d.RoomId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("tenancies_room_id_fkey");
        });

        modelBuilder.Entity<TenancyMember>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("tenancy_members_pkey");

            entity.ToTable("tenancy_members", tb => tb.HasComment("Thành viên phòng - BR-51. Invited: lời mời bằng email/số điện thoại đang chờ. Active với user_id null: thành viên tạm chưa có tài khoản; gộp tài khoản bằng cách gán user_id (đặt invite_email/invite_phone trên chính dòng đó để mời người ấy)."));

            entity.HasIndex(e => e.InviteEmail, "ix_tenancy_members_invite_email").HasFilter("(invite_email IS NOT NULL)");

            entity.HasIndex(e => e.TenancyId, "ix_tenancy_members_tenancy_id");

            entity.HasIndex(e => e.UserId, "ux_tenancy_members_one_active_tenancy")
                .IsUnique()
                .HasFilter("((user_id IS NOT NULL) AND ((status)::text = 'Active'::text))");

            entity.HasIndex(e => e.TenancyId, "ux_tenancy_members_one_representative")
                .IsUnique()
                .HasFilter("(is_representative AND ((status)::text = 'Active'::text))");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuidv7()")
                .HasColumnName("id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.DisplayName)
                .HasMaxLength(100)
                .HasColumnName("display_name");
            entity.Property(e => e.InviteEmail)
                .HasColumnType("citext")
                .HasColumnName("invite_email");
            entity.Property(e => e.InviteExpiresAt).HasColumnName("invite_expires_at");
            entity.Property(e => e.InvitePhone)
                .HasMaxLength(16)
                .HasColumnName("invite_phone");
            entity.Property(e => e.InvitedById).HasColumnName("invited_by_id");
            entity.Property(e => e.IsRepresentative).HasColumnName("is_representative");
            entity.Property(e => e.JoinedAt).HasColumnName("joined_at");
            entity.Property(e => e.LastReadMessageId).HasColumnName("last_read_message_id");
            entity.Property(e => e.LeftAt).HasColumnName("left_at");
            entity.Property(e => e.Phone)
                .HasMaxLength(16)
                .HasColumnName("phone");
            entity.Property(e => e.Status)
                .HasMaxLength(16)
                .HasColumnName("status");
            entity.Property(e => e.TenancyId).HasColumnName("tenancy_id");
            entity.Property(e => e.UserId).HasColumnName("user_id");

            entity.HasOne(d => d.InvitedBy).WithMany(p => p.TenancyMemberInvitedBies)
                .HasForeignKey(d => d.InvitedById)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("tenancy_members_invited_by_id_fkey");

            entity.HasOne(d => d.Tenancy).WithOne(p => p.TenancyMember)
                .HasForeignKey<TenancyMember>(d => d.TenancyId)
                .HasConstraintName("tenancy_members_tenancy_id_fkey");

            entity.HasOne(d => d.User).WithOne(p => p.TenancyMemberUser)
                .HasForeignKey<TenancyMember>(d => d.UserId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("tenancy_members_user_id_fkey");
        });

        modelBuilder.Entity<User>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("users_pkey");

            entity.ToTable("users", tb => tb.HasComment("Tài khoản (BR-01 đến BR-09). Có luôn tài khoản nhận tiền để sinh VietQR (FR-AUTH-07, BR-58)."));

            entity.HasIndex(e => e.CreatedAt, "ix_users_unverified_created_at").HasFilter("(is_verified = false)");

            entity.HasIndex(e => e.Email, "ux_users_email")
                .IsUnique()
                .HasFilter("(deleted_at IS NULL)");

            entity.HasIndex(e => e.Phone, "ux_users_phone")
                .IsUnique()
                .HasFilter("((phone IS NOT NULL) AND (deleted_at IS NULL))");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuidv7()")
                .HasColumnName("id");
            entity.Property(e => e.AvatarUrl)
                .HasMaxLength(500)
                .HasColumnName("avatar_url");
            entity.Property(e => e.BankAccountName)
                .HasMaxLength(100)
                .HasColumnName("bank_account_name");
            entity.Property(e => e.BankAccountNumber)
                .HasMaxLength(30)
                .HasColumnName("bank_account_number");
            entity.Property(e => e.BankBin)
                .HasMaxLength(8)
                .HasColumnName("bank_bin");
            entity.Property(e => e.BankName)
                .HasMaxLength(100)
                .HasColumnName("bank_name");
            entity.Property(e => e.CampusId).HasColumnName("campus_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.DateOfBirth).HasColumnName("date_of_birth");
            entity.Property(e => e.DeletedAt).HasColumnName("deleted_at");
            entity.Property(e => e.Email)
                .HasComment("Duy nhất trong các tài khoản chưa xóa, không phân biệt hoa thường. Xóa tài khoản thì 24 giờ sau mới đăng ký lại được (kiểm tra ở service).")
                .HasColumnType("citext")
                .HasColumnName("email");
            entity.Property(e => e.FailedLoginCount)
                .HasComment("Đăng nhập sai liên tiếp; đủ 5 lần thì khóa đăng nhập 15 phút (login_locked_until) - BR-05.")
                .HasColumnName("failed_login_count");
            entity.Property(e => e.FullName)
                .HasMaxLength(100)
                .HasColumnName("full_name");
            entity.Property(e => e.Gender)
                .HasMaxLength(16)
                .HasColumnName("gender");
            entity.Property(e => e.IsVerified)
                .HasComment("false đến khi nhập đúng OTP đăng ký; tài khoản false quá 12 giờ bị job xóa hẳn - BR-09.")
                .HasColumnName("is_verified");
            entity.Property(e => e.Language)
                .HasMaxLength(16)
                .HasDefaultValueSql("'Vi'::character varying")
                .HasColumnName("language");
            entity.Property(e => e.LastLoginAt).HasColumnName("last_login_at");
            entity.Property(e => e.LockReason)
                .HasMaxLength(500)
                .HasColumnName("lock_reason");
            entity.Property(e => e.LockedAt).HasColumnName("locked_at");
            entity.Property(e => e.LoginLockedUntil).HasColumnName("login_locked_until");
            entity.Property(e => e.PasswordHash)
                .HasMaxLength(256)
                .HasColumnName("password_hash");
            entity.Property(e => e.Phone)
                .HasMaxLength(16)
                .HasComment("Di động Việt Nam theo E.164 (+84...), không xác minh OTP - BR-02.")
                .HasColumnName("phone");
            entity.Property(e => e.Role)
                .HasMaxLength(16)
                .HasColumnName("role");
            entity.Property(e => e.Status)
                .HasMaxLength(16)
                .HasDefaultValueSql("'Active'::character varying")
                .HasColumnName("status");
            entity.Property(e => e.TermsAcceptedAt).HasColumnName("terms_accepted_at");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
            entity.Property(e => e.VerifiedAt).HasColumnName("verified_at");

            entity.HasOne(d => d.Campus).WithMany(p => p.Users)
                .HasForeignKey(d => d.CampusId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("users_campus_id_fkey");
        });

        modelBuilder.Entity<UserBlock>(entity =>
        {
            entity.HasKey(e => new { e.BlockerId, e.BlockedId, e.Kind }).HasName("user_blocks_pkey");

            entity.ToTable("user_blocks", tb => tb.HasComment("Block: chặn người dùng (BR-31, BR-42). HideRoommate: chỉ ẩn hồ sơ ở ghép khỏi gợi ý (FR-RM-07)."));

            entity.HasIndex(e => e.BlockedId, "ix_user_blocks_blocked_id");

            entity.Property(e => e.BlockerId).HasColumnName("blocker_id");
            entity.Property(e => e.BlockedId).HasColumnName("blocked_id");
            entity.Property(e => e.Kind)
                .HasMaxLength(16)
                .HasColumnName("kind");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");

            entity.HasOne(d => d.Blocked).WithMany(p => p.UserBlockBlockeds)
                .HasForeignKey(d => d.BlockedId)
                .HasConstraintName("user_blocks_blocked_id_fkey");

            entity.HasOne(d => d.Blocker).WithMany(p => p.UserBlockBlockers)
                .HasForeignKey(d => d.BlockerId)
                .HasConstraintName("user_blocks_blocker_id_fkey");
        });

        modelBuilder.Entity<Ward>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("wards_pkey");

            entity.ToTable("wards", tb => tb.HasComment("Xã/phường/đặc khu, kèm tỉnh/thành (địa giới 2 cấp từ 01/07/2025), import từ CSV - FR-ADM-07."));

            entity.HasIndex(e => e.ProvinceCode, "ix_wards_province_code");

            entity.HasIndex(e => e.Code, "wards_code_key").IsUnique();

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.Code)
                .HasMaxLength(10)
                .HasColumnName("code");
            entity.Property(e => e.Kind)
                .HasMaxLength(16)
                .HasColumnName("kind");
            entity.Property(e => e.Name)
                .HasMaxLength(100)
                .HasColumnName("name");
            entity.Property(e => e.ProvinceCode)
                .HasMaxLength(10)
                .HasColumnName("province_code");
            entity.Property(e => e.ProvinceKind)
                .HasMaxLength(16)
                .HasColumnName("province_kind");
            entity.Property(e => e.ProvinceName)
                .HasMaxLength(100)
                .HasColumnName("province_name");
        });

        OnModelCreatingPartial(modelBuilder);
    }

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder);
}
