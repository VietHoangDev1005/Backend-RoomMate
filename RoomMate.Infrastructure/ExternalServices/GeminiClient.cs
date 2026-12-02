using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.Exceptions;
using RoomMate.Domain.Settings;

namespace RoomMate.Infrastructure.ExternalServices;

/// <summary>
/// Gemini API: POST {BaseUrl}models/{model}:generateContent, header x-goog-api-key, trả JSON theo responseSchema.
/// BR-73: cả lần gọi (kể cả tải ảnh và thử model dự phòng) không quá TimeoutSeconds. Model chính quá tải (503, 500) hoặc hết
/// hạn mức (429) thì thử FallbackModel một lần trong thời gian còn lại.
/// </summary>
public sealed class GeminiClient : IGeminiClient
{
    private const int MaxImageBytes = 8 * 1024 * 1024;
    private readonly GeminiSettings settings;
    private readonly HttpClient http;
    private readonly HttpClient images;

    public GeminiClient(IOptions<GeminiSettings> options)
    {
        settings = options.Value;
        http = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(15) })
        {
            BaseAddress = new Uri(settings.BaseUrl.EndsWith('/') ? settings.BaseUrl : settings.BaseUrl + "/"),
            Timeout = Timeout.InfiniteTimeSpan, // thời gian do CancellationToken của từng lần gọi quyết định
        };
        if (settings.IsConfigured) http.DefaultRequestHeaders.TryAddWithoutValidation("x-goog-api-key", settings.ApiKey);
        images = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(15), AllowAutoRedirect = false })
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
    }

    public bool IsConfigured => settings.IsConfigured;

    public string Model => settings.Model;

    public async Task<GeminiReply> GenerateAsync(GeminiRequest request, CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));
        try
        {
            var parts = new List<object> { new { text = request.UserText } };
            if (request.ImageUrl is not null)
            {
                var (bytes, mime) = await DownloadImageAsync(request.ImageUrl, timeout.Token);
                parts.Add(new { inlineData = new { mimeType = mime, data = Convert.ToBase64String(bytes) } });
            }

            var body = new
            {
                systemInstruction = new { parts = new[] { new { text = request.SystemInstruction } } },
                contents = new[] { new { role = "user", parts } },
                generationConfig = new { responseMimeType = "application/json", responseSchema = request.ResponseSchema, temperature = request.Temperature },
            };

            var models = string.IsNullOrWhiteSpace(settings.FallbackModel) || settings.FallbackModel == settings.Model
                ? new[] { settings.Model }
                : new[] { settings.Model, settings.FallbackModel };
            for (var i = 0; ; i++)
            {
                using var res = await http.PostAsJsonAsync($"models/{models[i]}:generateContent", body, timeout.Token);
                if (res.IsSuccessStatusCode)
                    return Parse(await res.Content.ReadFromJsonAsync<JsonElement>(timeout.Token), models[i], (int)watch.ElapsedMilliseconds);

                var retryable = res.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable or HttpStatusCode.InternalServerError;
                if (retryable && i + 1 < models.Length) continue;
                throw res.StatusCode == HttpStatusCode.TooManyRequests
                    ? new AppException(503, "AI_QUOTA_EXHAUSTED", "Gemini free-tier quota is exhausted.")
                    : new AppException(503, "AI_UNAVAILABLE", $"Gemini returned {(int)res.StatusCode}.");
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new AppException(503, "AI_TIMEOUT", $"Gemini did not answer within {settings.TimeoutSeconds} seconds.");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException)
        {
            throw new AppException(503, "AI_UNAVAILABLE", $"Gemini request failed: {ex.Message}");
        }
    }

    private async Task<(byte[] Bytes, string Mime)> DownloadImageAsync(string url, CancellationToken ct)
    {
        using var res = await images.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        var mime = res.Content.Headers.ContentType?.MediaType;
        if (!res.IsSuccessStatusCode || mime is not ("image/jpeg" or "image/png" or "image/webp")
            || res.Content.Headers.ContentLength > MaxImageBytes)
            throw new AppException(503, "AI_IMAGE_UNAVAILABLE", "The meter photo could not be downloaded.");
        var bytes = await res.Content.ReadAsByteArrayAsync(ct);
        if (bytes.Length > MaxImageBytes) throw new AppException(503, "AI_IMAGE_UNAVAILABLE", "The meter photo is too large.");
        return (bytes, mime);
    }

    /// <summary>Ghép text của candidate đầu tiên (bỏ phần "thought"); bị chặn hoặc rỗng thì coi là lỗi.</summary>
    private static GeminiReply Parse(JsonElement root, string model, int latencyMs)
    {
        var text = "";
        if (root.TryGetProperty("candidates", out var candidates) && candidates.ValueKind == JsonValueKind.Array && candidates.GetArrayLength() > 0
            && candidates[0].TryGetProperty("content", out var content) && content.TryGetProperty("parts", out var parts))
        {
            text = string.Concat(parts.EnumerateArray()
                .Where(p => !(p.TryGetProperty("thought", out var t) && t.ValueKind == JsonValueKind.True))
                .Select(p => p.TryGetProperty("text", out var t) ? t.GetString() : null));
        }

        if (string.IsNullOrWhiteSpace(text)) throw new AppException(503, "AI_EMPTY_RESPONSE", "Gemini returned no content.");
        int? Tokens(string name) => root.TryGetProperty("usageMetadata", out var usage) && usage.TryGetProperty(name, out var v) && v.TryGetInt32(out var n) ? n : null;
        return new GeminiReply(text, root.TryGetProperty("modelVersion", out var mv) && mv.GetString() is { Length: > 0 } version ? version : model,
            Tokens("promptTokenCount"), Tokens("candidatesTokenCount"), latencyMs);
    }
}
