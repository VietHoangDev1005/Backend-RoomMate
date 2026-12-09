using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.Exceptions;
using StackExchange.Redis;

namespace RoomMate.Tests.Infrastructure;

/// <summary>
/// Dựng API thật trên database test riêng "roommate_test" ở PostgreSQL trên máy (tạo mới từ database/schema.sql mỗi lần chạy),
/// thay bộ gửi email bằng bản giả để đọc mã OTP và thay đồng hồ bằng FakeTimeProvider để thử các mốc thời gian.
/// Chuỗi kết nối gốc lấy từ biến môi trường ROOMMATE_TEST_DB, nếu không có thì từ ConnectionStrings:LocalConnection
/// trong RoomMate.Presentation/appsettings.Development.json. Không bao giờ chạy trên database Supabase dùng chung.
/// OTP mặc định lưu trong bộ nhớ (InMemoryOtpStore) để không tốn lượt lệnh Redis Upstash. Đặt ROOMMATE_TEST_REDIS=1 (CI làm vậy,
/// với Redis container) thì dùng Redis thật qua ConnectionStrings:Redis, tiền tố khóa riêng cho mỗi lần chạy, xóa sạch khi xong.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string TestDatabase = "roommate_test";

    public FakeTimeProvider Time { get; } = new(DateTimeOffset.UtcNow);

    public FakeEmailSender Emails { get; } = new();

    public FakeDivisionSource Divisions { get; } = new();

    public FakeTravelTimeProvider Travel { get; } = new();
    public FakePushSender Push { get; } = new();

    public FakeExternalLoginVerifier ExternalLogins { get; } = new();

    public FakeGeminiClient Gemini { get; } = new();

    public string ConnectionString { get; private set; } = "";

    public string RedisKeyPrefix { get; } = $"roommate-test:{Guid.NewGuid():N}:";

    /// <summary>Chỉ bật trên CI (Redis container); trên máy không gọi Redis Upstash.</summary>
    public static bool UseRealRedis => Environment.GetEnvironmentVariable("ROOMMATE_TEST_REDIS") == "1";

    public IOtpStore OtpStore => Services.GetRequiredService<IOtpStore>();

    public async Task InitializeAsync()
    {
        var root = SolutionRoot();
        var baseCs = Environment.GetEnvironmentVariable("ROOMMATE_TEST_DB") ?? ReadLocalConnection(root);

        var admin = new NpgsqlConnectionStringBuilder(baseCs) { Database = "postgres", Pooling = false };
        await using (var conn = new NpgsqlConnection(admin.ConnectionString))
        {
            await conn.OpenAsync();
            await new NpgsqlCommand($"DROP DATABASE IF EXISTS {TestDatabase} WITH (FORCE)", conn).ExecuteNonQueryAsync();
            await new NpgsqlCommand($"CREATE DATABASE {TestDatabase}", conn).ExecuteNonQueryAsync();
        }

        ConnectionString = new NpgsqlConnectionStringBuilder(baseCs) { Database = TestDatabase }.ConnectionString;
        await using (var conn = new NpgsqlConnection(ConnectionString))
        {
            await conn.OpenAsync();
            var schema = await File.ReadAllTextAsync(Path.Combine(root, "database", "schema.sql"));
            await new NpgsqlCommand(schema, conn).ExecuteNonQueryAsync();
        }

        // Biến môi trường được WebApplication.CreateBuilder đọc ngay từ đầu và ghi đè appsettings.Development.json.
        Environment.SetEnvironmentVariable("ConnectionStrings__DefaultConnection", ConnectionString);
        Environment.SetEnvironmentVariable("Otp__RedisKeyPrefix", RedisKeyPrefix);
        Environment.SetEnvironmentVariable("Jwt__Key", "test-jwt-signing-key-0123456789-0123456789");
        Environment.SetEnvironmentVariable("Jwt__RefreshTokenExpiryDays", "30");
        Environment.SetEnvironmentVariable("Admin__Email", "");
        // Không gọi provinces.open-api.vn khi chạy test: job đồng bộ tắt, nguồn thay bằng FakeDivisionSource.
        Environment.SetEnvironmentVariable("WardSync__Enabled", "false");
        Environment.SetEnvironmentVariable("WardSync__MinWards", "3");
        // Cloudinary giả: test chỉ kiểm chữ ký do API cấp, không bao giờ tải ảnh lên Cloudinary thật.
        Environment.SetEnvironmentVariable("Cloudinary__CloudName", TestCloudinary.CloudName);
        Environment.SetEnvironmentVariable("Cloudinary__ApiKey", TestCloudinary.ApiKey);
        Environment.SetEnvironmentVariable("Cloudinary__ApiSecret", TestCloudinary.ApiSecret);
        Environment.SetEnvironmentVariable("Cloudinary__UploadFolder", "roommate");
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        if (!UseRealRedis)
        {
            await base.DisposeAsync();
            return;
        }

        // Xóa mọi khóa Redis của lần chạy test này.
        var redis = Services.GetRequiredService<IConnectionMultiplexer>();
        var server = redis.GetServer(redis.GetEndPoints()[0]);
        var keys = new List<RedisKey>();
        await foreach (var key in server.KeysAsync(pattern: RedisKeyPrefix + "*")) keys.Add(key);
        if (keys.Count > 0) await redis.GetDatabase().KeyDeleteAsync(keys.ToArray());
        await base.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(Emails);
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Time);
            services.AddSingleton<IStartupFilter, TestClientIpStartupFilter>();
            services.RemoveAll<IAdministrativeDivisionSource>();
            services.AddSingleton<IAdministrativeDivisionSource>(Divisions);
            services.RemoveAll<ITravelTimeProvider>();
            services.AddSingleton<ITravelTimeProvider>(Travel);
            services.RemoveAll<IPushSender>();
            services.AddSingleton<IPushSender>(Push);
            services.RemoveAll<IExternalLoginVerifier>();
            services.AddSingleton<IExternalLoginVerifier>(ExternalLogins);
            services.RemoveAll<IGeminiClient>();
            services.AddSingleton<IGeminiClient>(Gemini);
            if (!UseRealRedis)
            {
                // Bỏ luôn kết nối Redis để chắc chắn test trên máy không gửi lệnh nào lên Upstash.
                services.RemoveAll<IConnectionMultiplexer>();
                services.RemoveAll<IOtpStore>();
                services.AddSingleton<IOtpStore, InMemoryOtpStore>();
            }
        });
    }

    public async Task<T?> ScalarAsync<T>(string sql, params (string Name, object? Value)[] parameters)
    {
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        var result = await cmd.ExecuteScalarAsync();
        return result is null or DBNull ? default : (T)result;
    }

    public async Task ExecuteAsync(string sql, params (string Name, object? Value)[] parameters)
    {
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync();
    }

    private static string SolutionRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "RoomMate.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Không tìm thấy thư mục chứa RoomMate.slnx.");
    }

    private static string ReadLocalConnection(string root)
    {
        var path = Path.Combine(root, "RoomMate.Presentation", "appsettings.Development.json");
        using var json = JsonDocument.Parse(File.ReadAllText(path));
        if (json.RootElement.TryGetProperty("ConnectionStrings", out var cs) && cs.TryGetProperty("LocalConnection", out var local))
            return local.GetString()!;
        throw new InvalidOperationException("Đặt biến môi trường ROOMMATE_TEST_DB hoặc ConnectionStrings:LocalConnection (PostgreSQL trên máy) để chạy test.");
    }
}

/// <summary>Tài khoản Cloudinary giả của test (không phải key thật).</summary>
public static class TestCloudinary
{
    public const string CloudName = "roommate-test";
    public const string ApiKey = "123456789012345";
    public const string ApiSecret = "test-cloudinary-secret";
}

/// <summary>Ghi lại email thay vì gửi; FailNext = true thì lần gửi kế tiếp ném lỗi như SMTP hỏng.</summary>
public sealed partial class FakeEmailSender : IEmailSender
{
    private readonly ConcurrentQueue<EmailMessage> _sent = new();

    public volatile bool FailNext;

    public IReadOnlyCollection<EmailMessage> Sent => _sent;

    public Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        if (FailNext)
        {
            FailNext = false;
            throw new InvalidOperationException("Simulated SMTP failure");
        }

        _sent.Enqueue(message);
        return Task.CompletedTask;
    }

    public EmailMessage LastTo(string email) =>
        _sent.Last(m => string.Equals(m.ToEmail, email, StringComparison.OrdinalIgnoreCase));

    public int CountTo(string email) => _sent.Count(m => string.Equals(m.ToEmail, email, StringComparison.OrdinalIgnoreCase));

    public string LastCodeFor(string email) => CodeRegex().Match(LastTo(email).TextBody).Value;

    [GeneratedRegex(@"(?m)^\d{6}$")]
    private static partial Regex CodeRegex();
}

/// <summary>TestServer không có IP thật; test đặt IP qua header X-Test-Client-IP để thử giới hạn theo IP.</summary>
public sealed class TestClientIpStartupFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(async (context, nextMiddleware) =>
        {
            if (context.Request.Headers.TryGetValue("X-Test-Client-IP", out var ip))
                context.Connection.RemoteIpAddress = IPAddress.Parse(ip!);
            await nextMiddleware();
        });
        next(app);
    };
}

/// <summary>Nguồn danh mục hành chính giả: test tự đặt danh mục và bảng xã cũ sang xã mới.</summary>
public sealed class FakeDivisionSource : IAdministrativeDivisionSource
{
    public DivisionSnapshot Snapshot { get; set; } = new([], [], []);

    /// <summary>(mã cũ, tên cũ) -> các mã xã mới đã đối chiếu.</summary>
    public Dictionary<(int Code, string Name), List<int>> Successors { get; } = new();

    public bool FailNext { get; set; }

    public Task<DivisionSnapshot> FetchAsync(CancellationToken ct)
    {
        if (!FailNext) return Task.FromResult(Snapshot);
        FailNext = false;
        throw new AppException(503, "WARD_SOURCE_UNAVAILABLE", "Source is down.");
    }

    public Task<List<int>> FindVerifiedSuccessorsAsync(int legacyCode, string legacyName, CancellationToken ct) =>
        Task.FromResult(Successors.GetValueOrDefault((legacyCode, legacyName)) ?? []);
}

/// <summary>
/// OpenRouteService giả: thời gian đi tính từ khoảng cách đường chim bay với tốc độ cố định
/// (đi bộ 1,25 m/s, xe đạp 4 m/s, xe máy 8 m/s). IsConfigured = false giống khi chưa có API key.
/// </summary>
public sealed class FakeTravelTimeProvider : ITravelTimeProvider
{
    public bool IsConfigured { get; set; }

    public bool Fail { get; set; }

    public int Calls { get; set; }

    public Task<List<TravelLeg>> GetLegsAsync(string profile, GeoPoint origin, List<GeoPoint> destinations, CancellationToken ct)
    {
        Calls++;
        if (Fail) throw new AppException(503, "TRAVEL_SOURCE_UNAVAILABLE", "OpenRouteService is down.");
        var speed = profile switch { TravelProfile.Walking => 1.25, TravelProfile.Cycling => 4.0, _ => 8.0 };
        return Task.FromResult(destinations.Select(d =>
        {
            var meters = Meters(origin, d);
            return new TravelLeg((int)Math.Round(meters * 1.3), (int)Math.Round(meters / speed));
        }).ToList());
    }

    public static double Meters(GeoPoint a, GeoPoint b)
    {
        const double r = 6_371_000;
        var dLat = (b.Latitude - a.Latitude) * Math.PI / 180;
        var dLon = (b.Longitude - a.Longitude) * Math.PI / 180;
        var h = Math.Pow(Math.Sin(dLat / 2), 2)
                + Math.Cos(a.Latitude * Math.PI / 180) * Math.Cos(b.Latitude * Math.PI / 180) * Math.Pow(Math.Sin(dLon / 2), 2);
        return 2 * r * Math.Asin(Math.Sqrt(h));
    }
}

/// <summary>Firebase giả: ghi lại mọi tin đẩy; token nằm trong InvalidTokens được báo là không còn hợp lệ.</summary>
public sealed class FakePushSender : IPushSender
{
    private readonly ConcurrentQueue<(string Token, PushMessage Message)> sent = new();

    public bool IsConfigured => true;

    public ConcurrentDictionary<string, bool> InvalidTokens { get; } = new();

    public IReadOnlyCollection<(string Token, PushMessage Message)> Sent => sent;

    public Task<List<string>> SendAsync(IReadOnlyList<string> tokens, PushMessage message, CancellationToken ct)
    {
        foreach (var token in tokens) sent.Enqueue((token, message));
        return Task.FromResult(tokens.Where(InvalidTokens.ContainsKey).ToList());
    }

    /// <summary>Đợi tin đẩy tới token (job gửi đẩy chạy nền); null nếu hết thời gian.</summary>
    public async Task<PushMessage?> WaitForAsync(string token, string type, TimeSpan? timeout = null)
    {
        var until = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        while (DateTime.UtcNow < until)
        {
            var hit = sent.FirstOrDefault(x => x.Token == token && x.Message.Type == type);
            if (hit.Message is not null) return hit.Message;
            await Task.Delay(50);
        }

        return null;
    }
}

/// <summary>Thay Google/Facebook khi test: token là khóa tra trong bảng do test đặt; token lạ là không hợp lệ.</summary>
public sealed class FakeExternalLoginVerifier : IExternalLoginVerifier
{
    public ConcurrentDictionary<string, ExternalIdentity> Tokens { get; } = new();

    public Task<ExternalIdentity> VerifyGoogleAsync(string idToken, CancellationToken ct) => Verify(ExternalLoginProvider.Google, idToken);

    public Task<ExternalIdentity> VerifyFacebookAsync(string accessToken, CancellationToken ct) => Verify(ExternalLoginProvider.Facebook, accessToken);

    private Task<ExternalIdentity> Verify(string provider, string token) =>
        Tokens.TryGetValue(token, out var identity) && identity.Provider == provider
            ? Task.FromResult(identity)
            : throw new AppException(401, "INVALID_EXTERNAL_TOKEN", "The sign-in is invalid or has expired.");
}

/// <summary>Gemini giả: test đặt Responder (trả JSON hoặc ném lỗi) và đọc lại các request đã gửi. Không bao giờ gọi Gemini thật.</summary>
public sealed class FakeGeminiClient : IGeminiClient
{
    public bool IsConfigured { get; set; } = true;

    public string Model => "fake-gemini";

    public ConcurrentQueue<GeminiRequest> Requests { get; } = new();

    public Func<GeminiRequest, GeminiReply>? Responder { get; set; }

    public void Reset()
    {
        IsConfigured = true;
        Responder = null;
        Requests.Clear();
    }

    public Task<GeminiReply> GenerateAsync(GeminiRequest request, CancellationToken ct)
    {
        Requests.Enqueue(request);
        return Responder is { } respond
            ? Task.FromResult(respond(request))
            : throw new AppException(503, "AI_UNAVAILABLE", "No fake Gemini response configured.");
    }

    public static GeminiReply Reply(object value) =>
        new(JsonSerializer.Serialize(value, new JsonSerializerOptions(JsonSerializerDefaults.Web)), "fake-gemini", 120, 30, 50);
}
