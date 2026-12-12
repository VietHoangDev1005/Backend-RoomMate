using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using RoomMate.Application;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.Entities;
using RoomMate.Domain.Enums;
using RoomMate.Domain.Settings;
using RoomMate.Infrastructure;
using RoomMate.Infrastructure.DBContext;
using RoomMate.Presentation.BackgroundServices;
using Microsoft.AspNetCore.Mvc;
using RoomMate.Domain.DTO;
using RoomMate.Presentation.Filters;
using RoomMate.Presentation.Middlewares;
using RoomMate.Presentation.OpenApi;
using RoomMate.Presentation.Realtime;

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

// ---------- Cấu hình: OTP (BR-03, BR-04, lưu trên Redis), JWT (BR-06), SMTP. Khóa bí mật nằm ở appsettings.Development.json hoặc biến môi trường ----------
builder.Services.Configure<OtpSettings>(config.GetSection("Otp"));
builder.Services.Configure<JwtSettings>(config.GetSection("Jwt"));
builder.Services.Configure<SmtpSettings>(config.GetSection("SmtpSettings"));
builder.Services.Configure<LoginSettings>(config.GetSection("Login"));
builder.Services.Configure<CloudinarySettings>(config.GetSection("Cloudinary"));
builder.Services.Configure<WardSyncSettings>(config.GetSection("WardSync"));
builder.Services.Configure<OpenRouteServiceSettings>(config.GetSection("OpenRouteService"));

// ---------- Gemini (FR-AI). Thiếu key thì API vẫn chạy: các nút AI chuyển sang cách làm thường (BR-73) ----------
builder.Services.Configure<GeminiSettings>(config.GetSection("Gemini"));
// NFR-12: dashboard đọc hạn mức từ đúng khóa cấu hình của từng dịch vụ.
builder.Services.Configure<QuotaSettings>(q =>
{
    q.Gemini = config.GetValue("Gemini:ProviderDailyRequestLimit", q.Gemini);
    q.OpenRouteService = config.GetValue("OpenRouteService:DailyRequestLimit", q.OpenRouteService);
    q.Smtp = config.GetValue("SmtpSettings:DailySendLimit", q.Smtp);
    q.WarningPercent = config.GetValue("Gemini:QuotaWarningPercent", q.WarningPercent);
});
if (!(config.GetSection("Gemini").Get<GeminiSettings>() ?? new GeminiSettings()).IsConfigured)
    Console.WriteLine("[WARN] Gemini:ApiKey chưa được cấu hình: các tính năng AI sẽ dùng cách làm thường.");

// ---------- Đăng nhập Google, Facebook (FR-AUTH-10). Thiếu key thì API vẫn chạy, nút tương ứng trả 503 ----------
builder.Services.Configure<GoogleAuthSettings>(config.GetSection("GoogleAuth"));
builder.Services.Configure<FacebookAuthSettings>(config.GetSection("FacebookAuth"));
if (!(config.GetSection("GoogleAuth").Get<GoogleAuthSettings>() ?? new GoogleAuthSettings()).IsConfigured)
    Console.WriteLine("[WARN] GoogleAuth:WebClientId chưa được cấu hình: đăng nhập bằng Google sẽ báo lỗi.");
if (!(config.GetSection("FacebookAuth").Get<FacebookAuthSettings>() ?? new FacebookAuthSettings()).IsConfigured)
    Console.WriteLine("[WARN] FacebookAuth:AppId/AppSecret chưa được cấu hình: đăng nhập bằng Facebook sẽ báo lỗi.");

// ---------- Thanh toán đẩy tin qua SePay (FR-BOOST, BR-90 đến BR-94) ----------
builder.Services.Configure<SePaySettings>(config.GetSection("SePay"));
builder.Services.Configure<List<BoostPackageOption>>(config.GetSection("BoostPackages"));
var sePay = config.GetSection("SePay").Get<SePaySettings>() ?? new SePaySettings();
// Chưa khai báo SePay thì API vẫn chạy (các chức năng khác không phụ thuộc); chỉ chặn khi deploy production.
if (!sePay.IsConfigured)
{
    if (!isDev) throw new InvalidOperationException("Thiếu cấu hình SePay (SePay__WebhookApiKey, SePay__BankCode, SePay__AccountNumber, SePay__AccountName).");
    Console.WriteLine("[WARN] SePay chưa được cấu hình đủ: chức năng thanh toán đẩy tin sẽ báo lỗi cho tới khi điền mục SePay.");
}
if (Required("Jwt:Key").Length < 32) throw new InvalidOperationException("Jwt:Key phải dài tối thiểu 32 ký tự.");

// ---------- Service, Repository (Application và Infrastructure) ----------
builder.Services.AddApplication();
builder.Services.AddInfrastructure(config, isDev);

// ---------- Xác thực bằng access token JWT (BR-06) ----------
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtSettings>, TimeProvider>((options, jwtOptions, time) =>
    {
        var jwt = jwtOptions.Value;
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = jwt.Issuer,
            ValidAudience = jwt.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key)),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            NameClaimType = "sub",
            RoleClaimType = ClaimTypes.Role,
            // Kiểm tra hạn token theo cùng đồng hồ với lúc cấp token (TimeProvider), lệch tối đa 30 giây.
            LifetimeValidator = (notBefore, expires, _, _) =>
            {
                var now = time.GetUtcNow().UtcDateTime;
                var skew = TimeSpan.FromSeconds(30);
                return (notBefore is null || notBefore <= now + skew) && expires is not null && now - skew < expires;
            },
        };
        // 401 / 403 trả JSON cùng dạng với các lỗi khác.
        options.Events = new JwtBearerEvents
        {
            // WebSocket của trình duyệt không gửi được header Authorization: SignalR gửi token qua query access_token, chỉ nhận ở /hubs.
            OnMessageReceived = context =>
            {
                var token = context.Request.Query["access_token"];
                if (!string.IsNullOrEmpty(token) && context.HttpContext.Request.Path.StartsWithSegments("/hubs")) context.Token = token;
                return Task.CompletedTask;
            },
            // Staff bị khóa mất quyền quản trị ngay, không đợi access token hết hạn. Chỉ kiểm tra Staff (ít request) để không
            // thêm truy vấn cho mọi request của người dùng thường; dịch vụ của người dùng thường tự kiểm tra trạng thái khóa.
            OnTokenValidated = async context =>
            {
                if (context.Principal?.IsInRole(UserRole.Staff) != true) return;
                var users = context.HttpContext.RequestServices.GetRequiredService<IUserRepository>();
                var id = Guid.Parse(context.Principal.FindFirst("sub")!.Value);
                if (await users.GetByIdAsync(id, context.HttpContext.RequestAborted) is not { Status: UserStatus.Active }) context.Fail("Account locked.");
            },
            OnChallenge = async context =>
            {
                context.HandleResponse();
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsJsonAsync(APIResponse.Fail("Please sign in to continue.", 401, new ApiError("UNAUTHORIZED")));
            },
            OnForbidden = context =>
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return context.Response.WriteAsJsonAsync(
                    APIResponse.Fail("You do not have permission to perform this action.", 403, new ApiError("FORBIDDEN")));
            },
        };
    });
builder.Services.AddAuthorization();

// ---------- Realtime (SignalR) và thông báo (FR-NOTI) ----------
builder.Services.AddSignalR();
builder.Services.AddSingleton<PresenceTracker>();
builder.Services.AddSingleton<IRealtimePublisher, SignalRRealtimePublisher>();

// ---------- Job nền (BackgroundService, không dùng Hangfire) ----------
builder.Services.AddSingleton<JobMonitor>();
builder.Services.AddSingleton<UnverifiedAccountCleanupJob>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<UnverifiedAccountCleanupJob>());
builder.Services.AddSingleton<ListingMaintenanceJob>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<ListingMaintenanceJob>());
builder.Services.AddSingleton<WardSyncJob>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<WardSyncJob>());
builder.Services.AddSingleton<TravelTimeJob>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<TravelTimeJob>());
builder.Services.AddSingleton<AppointmentStatusJob>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<AppointmentStatusJob>());
builder.Services.AddHostedService<PushDispatchJob>();
builder.Services.AddSingleton<NotificationJob>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<NotificationJob>());
builder.Services.AddSingleton<InvoiceJob>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<InvoiceJob>());
builder.Services.AddSingleton<RoommateJob>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<RoommateJob>());

// ---------- API ----------
// Mọi response của controller theo quy ước APIResponse { statusCode, message, content, error }.
builder.Services.AddControllers(options => options.Filters.Add<ApiResponseFilter>())
    .ConfigureApiBehaviorOptions(options =>
        // Body sai định dạng JSON hoặc sai kiểu dữ liệu: cùng dạng lỗi VALIDATION_FAILED như lỗi kiểm tra ở service.
        options.InvalidModelStateResponseFactory = context =>
        {
            var errors = context.ModelState.Where(e => e.Value?.Errors.Count > 0)
                .ToDictionary(e => string.IsNullOrEmpty(e.Key) ? "body" : char.ToLowerInvariant(e.Key[0]) + e.Key[1..],
                    e => e.Value!.Errors.Select(x => string.IsNullOrEmpty(x.ErrorMessage) ? "The value is invalid." : x.ErrorMessage).ToArray());
            return new BadRequestObjectResult(
                APIResponse.Fail("One or more fields are invalid.", 400, new ApiError("VALIDATION_FAILED", errors)));
        });
builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer<BearerSecurityTransformer>();
    options.AddOperationTransformer<BearerSecurityTransformer>();
});

var app = builder.Build();

await SeedAdminAsync(app);

if (isDev)
{
    app.MapOpenApi();   // /openapi/v1.json
    // Trang thử API: http://localhost:5163/swagger. Đọc lại /openapi/v1.json ở trên; nút Authorize nhận accessToken khi đăng nhập.
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/openapi/v1.json", "RoomMate API v1");
        options.DocumentTitle = "RoomMate API";
        options.EnablePersistAuthorization();   // tải lại trang không mất token đã dán
        options.EnableTryItOutByDefault();
        options.DisplayRequestDuration();
    });
}

app.UseMiddleware<ExceptionMiddleware>();
app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapHub<RealtimeHub>("/hubs/realtime");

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
    admin.PasswordHash = scope.ServiceProvider.GetRequiredService<IPasswordHashService>().Hash(password);
    db.Users.Add(admin);
    await db.SaveChangesAsync();
}

// Cho phép project test dựng API thật bằng WebApplicationFactory<Program>.
public partial class Program;
