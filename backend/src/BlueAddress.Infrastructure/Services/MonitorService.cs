using BlueAddress.Application.Common;
using BlueAddress.Domain;
using BlueAddress.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BlueAddress.Infrastructure.Services;

public record TelemetryDay(DateOnly Date, int Errors, int MapLoads, double? MapAvgMs, double? MapP95Ms, int TileFails);
public record TelemetryError(DateTime At, string? Message, string? Url, string? UserAgent);
public record TelemetryTop(string Message, int Count, DateTime LastAt);
public record TelemetryStats(List<TelemetryDay> Daily, List<TelemetryError> Recent, List<TelemetryTop> Top);
public record DbStats(long DbSizeBytes, long Houses, long Users, long AuditLogs, string? PostgresVersion);

/// <summary>QT-10 Giám sát: client telemetry (JS errors, map/page load time) and database statistics.</summary>
public class MonitorService(AppDbContext db)
{
    public async Task<TelemetryStats> StatsAsync(int days, CancellationToken ct)
    {
        days = Math.Clamp(days, 1, 90);
        var from = DateTime.UtcNow.Date.AddDays(-(days - 1)).AddHours(-7);
        var rows = await db.ClientTelemetry.AsNoTracking().Where(t => t.At >= from).Select(t => new { t.At, t.Kind, t.ValueMs }).ToListAsync(ct);
        var daily = Enumerable.Range(0, days).Select(i => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7).Date.AddDays(-(days - 1) + i))).Select(d =>
        {
            var dayRows = rows.Where(r => DateOnly.FromDateTime(r.At.AddHours(7)) == d).ToList();
            var maps = dayRows.Where(r => r.Kind == "mapload" && r.ValueMs is not null).Select(r => r.ValueMs!.Value).OrderBy(x => x).ToList();
            return new TelemetryDay(d, dayRows.Count(r => r.Kind == "error"), maps.Count,
                maps.Count == 0 ? null : Math.Round(maps.Average()), maps.Count == 0 ? null : maps[(int)Math.Min(maps.Count - 1, Math.Ceiling(maps.Count * 0.95) - 1)],
                dayRows.Count(r => r.Kind == "tilefail"));
        }).ToList();
        var recent = await db.ClientTelemetry.AsNoTracking().Where(t => t.Kind == "error" && t.At >= from).OrderByDescending(t => t.At).Take(50)
            .Select(t => new TelemetryError(t.At, t.Message, t.Url, t.UserAgent)).ToListAsync(ct);
        var top = await db.ClientTelemetry.AsNoTracking().Where(t => t.Kind == "error" && t.At >= from && t.Message != null).GroupBy(t => t.Message!)
            .Select(g => new { Message = g.Key, Count = g.Count(), LastAt = g.Max(x => x.At) }).OrderByDescending(g => g.Count).Take(10).ToListAsync(ct);
        return new TelemetryStats(daily, recent, top.Select(t => new TelemetryTop(t.Message, t.Count, t.LastAt)).ToList());
    }

    public async Task<DbStats> DbStatsAsync(CancellationToken ct)
    {
        db.EnterSystemScope();
        var size = (await db.Database.SqlQueryRaw<long>("select pg_database_size(current_database()) as \"Value\"").ToListAsync(ct)).FirstOrDefault();
        var ver = (await db.Database.SqlQueryRaw<string>("select current_setting('server_version') as \"Value\"").ToListAsync(ct)).FirstOrDefault();
        return new DbStats(size, await db.Houses.LongCountAsync(ct), await db.Users.LongCountAsync(ct), await db.AuditLogs.LongCountAsync(ct), ver);
    }

    /// <summary>Retention: telemetry 90 days, integration call log 180 days (run by the nightly job).</summary>
    public async Task CleanupAsync(CancellationToken ct)
    {
        await db.ClientTelemetry.Where(t => t.At < DateTime.UtcNow.AddDays(-90)).ExecuteDeleteAsync(ct);
        await db.ApiCallLogs.Where(t => t.At < DateTime.UtcNow.AddDays(-180)).ExecuteDeleteAsync(ct);
    }

}
