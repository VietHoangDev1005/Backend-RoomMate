using System.Diagnostics;
using Microsoft.Extensions.Options;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Application.ServiceInterfaces;
using RoomMate.Domain.Entities;
using RoomMate.Domain.Enums;
using RoomMate.Domain.Exceptions;
using RoomMate.Domain.Settings;

namespace RoomMate.Application.Services;

/// <summary>BR-22, BR-23, BR-24, NFR-12. Scoped: job nền tạo scope mới cho mỗi lượt chạy.</summary>
public sealed class TravelTimeService(
    ITravelTimeRepository travel,
    ITravelTimeProvider provider,
    IUnitOfWork unitOfWork,
    IOptions<OpenRouteServiceSettings> options,
    TimeProvider timeProvider) : ITravelTimeService
{
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    // Mốc tạm dừng dùng chung cho mọi lượt (service là scoped nên để static): ORS lỗi hoặc hết hạn mức thì chờ sang ngày.
    private static DateTime pausedUntil = DateTime.MinValue;

    public async Task<TravelTimeRunResult> RunAsync(CancellationToken ct)
    {
        var settings = options.Value;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var straightLines = await travel.RefreshStraightLinesAsync(null, null, ct);
        if (!provider.IsConfigured || now < pausedUntil) return new TravelTimeRunResult(straightLines, 0, 0, now < pausedUntil);

        var since = StartOfVietnamDay(now);
        var used = await travel.CountRequestsSinceAsync(since, ct);
        int timed = 0, requests = 0;
        foreach (var pending in await travel.GetPendingAsync(settings.BatchSize, ct))
        {
            // Mỗi dãy trọ tốn 3 request; không đủ thì để mai (BR-24).
            if (used + requests + 3 > settings.DailyRequestLimit) return Pause(since);

            var times = new Dictionary<Guid, (int? Road, int? Walk, int? Bike, int? Motorbike)>();
            if (pending.Campuses.Count > 0)
            {
                var origin = new GeoPoint(pending.Latitude, pending.Longitude);
                var destinations = pending.Campuses.Select(c => new GeoPoint(c.Latitude, c.Longitude)).ToList();
                List<TravelLeg> walk, bike, motorbike;
                try
                {
                    walk = await CallAsync(TravelProfile.Walking, origin, destinations, ct);
                    bike = await CallAsync(TravelProfile.Cycling, origin, destinations, ct);
                    motorbike = await CallAsync(TravelProfile.Motorbike, origin, destinations, ct);
                }
                catch (AppException)
                {
                    await unitOfWork.SaveChangesAsync(ct);
                    return Pause(since);
                }

                for (var i = 0; i < pending.Campuses.Count; i++)
                    times[pending.Campuses[i].CampusId] = (motorbike[i].DistanceMeters, walk[i].DurationSeconds, bike[i].DurationSeconds, motorbike[i].DurationSeconds);
            }

            await travel.SaveTimesAsync(pending.PropertyId, times, now, ct);
            timed++;
        }

        await unitOfWork.SaveChangesAsync(ct);
        return new TravelTimeRunResult(straightLines, timed, requests, false);

        async Task<List<TravelLeg>> CallAsync(string profile, GeoPoint origin, List<GeoPoint> destinations, CancellationToken token)
        {
            var watch = Stopwatch.StartNew();
            requests++;
            try
            {
                var legs = await provider.GetLegsAsync(profile, origin, destinations, token);
                if (legs.Count != destinations.Count) throw new AppException(503, "TRAVEL_SOURCE_INVALID", "OpenRouteService returned a matrix of the wrong size.");
                Log(true, null);
                return legs;
            }
            catch (AppException ex)
            {
                Log(false, ex.Code);
                throw;
            }

            void Log(bool success, string? error) => travel.AddLog(new ExternalLog
            {
                Provider = ExternalProvider.OpenRouteService, LatencyMs = (int)watch.ElapsedMilliseconds, Success = success,
                ErrorCode = error, CountedTowardQuota = true, CreatedAt = now,
            });
        }

        TravelTimeRunResult Pause(DateTime dayStart)
        {
            pausedUntil = dayStart.AddDays(1);
            return new TravelTimeRunResult(straightLines, timed, requests, true);
        }
    }

    /// <summary>0:00 hôm nay theo giờ Việt Nam, đổi về UTC.</summary>
    private static DateTime StartOfVietnamDay(DateTime utcNow) => (utcNow + VietnamOffset).Date - VietnamOffset;

    /// <summary>Cho test: bỏ mốc tạm dừng.</summary>
    public static void ResetPause() => pausedUntil = DateTime.MinValue;
}
