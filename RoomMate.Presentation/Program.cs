using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using RoomMate.Application;
using RoomMate.Domain.Entities;
using RoomMate.Domain.Enums;
using RoomMate.Infrastructure;
using RoomMate.Infrastructure.DBContext;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;
var isDev = builder.Environment.IsDevelopment();

// ---------- PostgreSQL + PostGIS (EF Core, Database-First: schema ở database/schema.sql) ----------
var postgres = Required("ConnectionStrings:DefaultConnection");
builder.Services.AddDbContext<AppDbContext>(options =>
{
    options.UseNpgsql(postgres, npgsql => npgsql.UseNetTopologySuite());   // cột geography(point, 4326)
    if (isDev) options.EnableDetailedErrors();
});

// ---------- Service, Repository (Application và Infrastructure) ----------
builder.Services.AddApplication();
builder.Services.AddInfrastructure(config, isDev);

// ---------- API ----------
builder.Services.AddControllers();
builder.Services.AddOpenApi();

var app = builder.Build();

await SeedAdminAsync(app);

if (isDev)
{
    app.MapOpenApi();   // /openapi/v1.json
}

app.UseHttpsRedirection();
app.MapControllers();

// ---------- /health: kiểm tra kết nối PostgreSQL ----------
app.MapGet("/health", async (AppDbContext db, CancellationToken ct) =>
{
    var postgresOk = await db.Database.CanConnectAsync(ct);
    var result = new { status = postgresOk ? "healthy" : "unhealthy", postgres = postgresOk };
    return postgresOk ? Results.Ok(result) : Results.Json(result, statusCode: 503);
});

app.Run();

string Required(string key)
{
    var value = config[key];
    if (string.IsNullOrWhiteSpace(value) || value.Contains('<'))
        throw new InvalidOperationException(
            $"Thiếu cấu hình {key}. Điền trong appsettings.Development.json (máy bạn) hoặc biến môi trường {key.Replace(":", "__")} (khi deploy).");
    return value;
}

// BR-01: tài khoản Admin chỉ được tạo bằng dữ liệu khởi tạo. Lấy từ cấu hình Admin:Email / Admin:Password
// (biến môi trường Admin__Email, Admin__Password), không commit mật khẩu. Chỉ tạo khi chưa có Admin nào.
static async Task SeedAdminAsync(WebApplication app)
{
    var email = app.Configuration["Admin:Email"];
    var password = app.Configuration["Admin:Password"];
    if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password) || password.Contains('<')) return;

    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    if (await db.Users.AnyAsync(u => u.Role == UserRole.Admin)) return;

    var now = DateTime.UtcNow;
    var admin = new User
    {
        Role = UserRole.Admin,
        Email = email,
        FullName = app.Configuration["Admin:FullName"] ?? "Quản trị viên",
        TermsAcceptedAt = now,
        IsVerified = true,
        VerifiedAt = now,
    };
    admin.PasswordHash = new PasswordHasher<User>().HashPassword(admin, password);
    db.Users.Add(admin);
    await db.SaveChangesAsync();
}
