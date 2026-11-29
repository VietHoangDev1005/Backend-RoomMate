using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.Exceptions;
using RoomMate.Domain.Settings;

namespace RoomMate.Infrastructure.ExternalServices;

/// <summary>
/// OpenRouteService Matrix API v2: POST {BaseUrl}v2/matrix/{profile} (BaseUrl mặc định https://api.heigit.org/openrouteservice/),
/// header Authorization = API key,
/// body { locations: [[lon, lat], ...], sources: [0], destinations: [1..n], metrics: ["distance","duration"], units: "m" }.
/// Kết quả durations[0][i] (giây) và distances[0][i] (mét), null khi không có đường.
/// </summary>
public sealed class OpenRouteServiceClient : ITravelTimeProvider
{
    private readonly HttpClient http;
    private readonly OpenRouteServiceSettings settings;

    public OpenRouteServiceClient(IOptions<OpenRouteServiceSettings> options)
    {
        settings = options.Value;
        http = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(15) })
        {
            BaseAddress = new Uri(settings.BaseUrl.EndsWith('/') ? settings.BaseUrl : settings.BaseUrl + "/"),
            Timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds),
        };
        if (settings.IsConfigured) http.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", settings.ApiKey);
    }

    public bool IsConfigured => settings.IsConfigured;

    private sealed record MatrixResponse(
        [property: JsonPropertyName("durations")] List<List<double?>>? Durations,
        [property: JsonPropertyName("distances")] List<List<double?>>? Distances);

    public async Task<List<TravelLeg>> GetLegsAsync(string profile, GeoPoint origin, List<GeoPoint> destinations, CancellationToken ct)
    {
        var locations = new List<double[]> { new[] { origin.Longitude, origin.Latitude } };
        locations.AddRange(destinations.Select(d => new[] { d.Longitude, d.Latitude }));
        var body = new
        {
            locations,
            sources = new[] { 0 },
            destinations = Enumerable.Range(1, destinations.Count).ToArray(),
            metrics = new[] { "distance", "duration" },
            units = "m",
        };

        try
        {
            using var res = await http.PostAsJsonAsync($"v2/matrix/{profile}", body, ct);
            if (res.StatusCode == HttpStatusCode.TooManyRequests)
                throw new AppException(503, "TRAVEL_QUOTA_EXCEEDED", "OpenRouteService daily or per-minute quota is exhausted.");
            res.EnsureSuccessStatusCode();
            var matrix = await res.Content.ReadFromJsonAsync<MatrixResponse>(ct);
            var durations = matrix?.Durations?.FirstOrDefault();
            var distances = matrix?.Distances?.FirstOrDefault();
            if (durations is null || distances is null || durations.Count != destinations.Count || distances.Count != destinations.Count)
                throw new AppException(503, "TRAVEL_SOURCE_INVALID", "OpenRouteService returned an unexpected matrix.");

            return durations.Select((d, i) => new TravelLeg(Round(distances[i]), Round(d))).ToList();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException { CancellationToken.IsCancellationRequested: false }
                                       or System.Text.Json.JsonException)
        {
            throw new AppException(503, "TRAVEL_SOURCE_UNAVAILABLE", $"OpenRouteService failed: {ex.Message}");
        }

        static int? Round(double? value) => value is { } v ? (int)Math.Round(v) : null;
    }
}
