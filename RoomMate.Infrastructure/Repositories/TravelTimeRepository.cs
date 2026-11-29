using Microsoft.EntityFrameworkCore;
using RoomMate.Application.RepositoryInterfaces;
using RoomMate.Domain.Entities;
using RoomMate.Domain.Enums;
using RoomMate.Infrastructure.DBContext;

namespace RoomMate.Infrastructure.Repositories;

public sealed class TravelTimeRepository(AppDbContext db) : ITravelTimeRepository
{
    public Task<int> RefreshStraightLinesAsync(Guid? propertyId, Guid? campusId, CancellationToken ct) =>
        // Khoảng cách geography (mét, trên mặt cầu). Dòng đã có thì chỉ cập nhật khoảng cách, giữ thời gian đi đã tính.
        db.Database.ExecuteSqlAsync($"""
            INSERT INTO property_campus_travel (property_id, campus_id, straight_line_meters)
            SELECT p.id, c.id, round(ST_Distance(p.location, c.location))::int
            FROM properties p
            JOIN campuses c ON ST_DWithin(p.location, c.location, {ITravelTimeRepository.MaxStraightLineMeters}) AND NOT c.is_hidden
            WHERE p.deleted_at IS NULL
              AND ({propertyId}::uuid IS NULL OR p.id = {propertyId})
              AND ({campusId}::uuid IS NULL OR c.id = {campusId})
              AND ({propertyId}::uuid IS NOT NULL OR {campusId}::uuid IS NOT NULL OR p.travel_times_computed_at IS NULL)
            ON CONFLICT (property_id, campus_id) DO UPDATE SET straight_line_meters = EXCLUDED.straight_line_meters
            """, ct);

    public async Task ResetCampusAsync(Guid campusId, CancellationToken ct)
    {
        await db.PropertyCampusTravels.Where(t => t.CampusId == campusId).ExecuteDeleteAsync(ct);
        await db.Database.ExecuteSqlAsync($"""
            UPDATE properties p SET travel_times_computed_at = NULL
            FROM campuses c
            WHERE c.id = {campusId} AND p.deleted_at IS NULL
              AND ST_DWithin(p.location, c.location, {ITravelTimeRepository.MaxStraightLineMeters})
            """, ct);
    }

    public async Task<List<PendingTravel>> GetPendingAsync(int limit, CancellationToken ct)
    {
        var properties = await db.Properties.AsNoTracking()
            .Where(p => p.TravelTimesComputedAt == null)
            .OrderBy(p => p.UpdatedAt)
            .Take(limit)
            .Select(p => new
            {
                p.Id,
                p.Location,
                Campuses = p.PropertyCampusTravels.Where(t => !t.Campus.IsHidden).Select(t => new { t.CampusId, t.Campus.Location }).ToList(),
            })
            .ToListAsync(ct);
        return properties.Select(p => new PendingTravel(p.Id, p.Location.Y, p.Location.X,
            p.Campuses.Select(c => (c.CampusId, c.Location.Y, c.Location.X)).ToList())).ToList();
    }

    public async Task SaveTimesAsync(Guid propertyId, IReadOnlyDictionary<Guid, (int? Road, int? Walk, int? Bike, int? Motorbike)> times,
        DateTime now, CancellationToken ct)
    {
        var rows = await db.PropertyCampusTravels.Where(t => t.PropertyId == propertyId).ToListAsync(ct);
        foreach (var row in rows)
        {
            if (!times.TryGetValue(row.CampusId, out var t)) continue;
            row.RoadDistanceMeters = t.Road;
            row.WalkSeconds = t.Walk;
            row.BikeSeconds = t.Bike;
            row.MotorbikeSeconds = t.Motorbike;
            row.ComputedAt = now;
        }

        await db.Properties.Where(p => p.Id == propertyId).ExecuteUpdateAsync(s => s.SetProperty(p => p.TravelTimesComputedAt, now), ct);
        await db.SaveChangesAsync(ct);
    }

    public Task<int> CountRequestsSinceAsync(DateTime since, CancellationToken ct) =>
        db.ExternalLogs.CountAsync(l => l.Provider == ExternalProvider.OpenRouteService && l.CreatedAt >= since, ct);

    public void AddLog(ExternalLog log) => db.ExternalLogs.Add(log);
}
