using BlueAddress.Application.Common;
using BlueAddress.Infrastructure.Persistence;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace BlueAddress.Api.Infrastructure;

/// <summary>QT-10: ASP.NET HealthChecks for every dependency (shown on "Tình trạng hệ thống", /health/ready).</summary>
public static class HealthSetup
{
    public static IServiceCollection AddAppHealthChecks(this IServiceCollection services) => services.AddHealthChecks()
        .AddCheck<PostgresHealthCheck>("postgres", tags: ["ready"])
        .AddCheck<PostgisHealthCheck>("postgis", tags: ["ready"])
        .AddCheck<StorageHealthCheck>("minio", tags: ["ready"])
        .AddCheck<OsrmHealthCheck>("osrm", failureStatus: HealthStatus.Degraded)
        .AddCheck<HangfireHealthCheck>("hangfire")
        .AddCheck<BackupHealthCheck>("backup", failureStatus: HealthStatus.Degraded)
        .AddCheck<DiskHealthCheck>("disk", failureStatus: HealthStatus.Degraded)
        .Services;

    public static readonly Dictionary<string, string> Names = new()
    {
        ["postgres"] = "Cơ sở dữ liệu PostgreSQL", ["postgis"] = "PostGIS (dữ liệu không gian)", ["minio"] = "Lưu trữ tệp MinIO",
        ["osrm"] = "Dịch vụ chỉ đường OSRM", ["hangfire"] = "Tác vụ nền Hangfire", ["backup"] = "Sao lưu hằng ngày", ["disk"] = "Dung lượng đĩa",
    };
}

public class PostgresHealthCheck(AppDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            var v = (await db.Database.SqlQueryRaw<string>("select current_setting('server_version') as \"Value\"").ToListAsync(ct)).FirstOrDefault();
            return HealthCheckResult.Healthy("PostgreSQL " + v);
        }
        catch (Exception ex) { return HealthCheckResult.Unhealthy("Không kết nối được CSDL: " + ex.Message); }
    }
}

public class PostgisHealthCheck(AppDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            var v = (await db.Database.SqlQueryRaw<string>("select postgis_full_version() as \"Value\"").ToListAsync(ct)).FirstOrDefault() ?? "";
            var shortV = System.Text.RegularExpressions.Regex.Match(v, "POSTGIS=\"([^\"]+)\"").Groups[1].Value;
            return HealthCheckResult.Healthy("PostGIS " + (shortV.Length > 0 ? shortV : v), new Dictionary<string, object> { ["full"] = v });
        }
        catch (Exception ex) { return HealthCheckResult.Unhealthy("PostGIS không sẵn sàng: " + ex.Message); }
    }
}

public class StorageHealthCheck(IFileStorage storage) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default) =>
        await storage.HealthAsync(ct) ? HealthCheckResult.Healthy("Kết nối được kho lưu trữ tệp") : HealthCheckResult.Unhealthy("Không kết nối được kho lưu trữ tệp");
}

public class OsrmHealthCheck(IHttpClientFactory http, IConfiguration cfg) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        var url = (cfg["Routing:OsrmUrl"] ?? "http://localhost:5000/").TrimEnd('/');
        try
        {
            using var c = http.CreateClient();
            c.Timeout = TimeSpan.FromSeconds(4);
            using var r = await c.GetAsync($"{url}/route/v1/driving/106.413,10.535;106.420,10.540?overview=false", ct);
            return r.IsSuccessStatusCode ? HealthCheckResult.Healthy("OSRM trả lời bình thường")
                : HealthCheckResult.Degraded($"OSRM trả mã {(int)r.StatusCode}; chỉ đường dùng đường thẳng dự phòng");
        }
        catch (Exception ex) { return HealthCheckResult.Degraded("OSRM không truy cập được; chỉ đường dùng đường thẳng dự phòng (" + ex.Message + ")"); }
    }
}

public class HangfireHealthCheck(IConfiguration cfg) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        if (!cfg.GetValue("Jobs:Enabled", true)) return Task.FromResult(HealthCheckResult.Degraded("Tác vụ nền đang tắt (Jobs:Enabled=false)"));
        try
        {
            var m = JobStorage.Current.GetMonitoringApi();
            var stats = m.GetStatistics();
            var data = new Dictionary<string, object>
            {
                ["servers"] = stats.Servers, ["enqueued"] = stats.Enqueued, ["processing"] = stats.Processing, ["failed"] = stats.Failed,
                ["succeeded"] = stats.Succeeded, ["recurring"] = stats.Recurring,
            };
            return Task.FromResult(stats.Servers > 0
                ? HealthCheckResult.Healthy($"{stats.Servers} máy chủ tác vụ, {stats.Recurring} tác vụ định kỳ, {stats.Failed} lỗi", data)
                : HealthCheckResult.Unhealthy("Không có máy chủ tác vụ nền đang chạy", data: data));
        }
        catch (Exception ex) { return Task.FromResult(HealthCheckResult.Unhealthy("Không đọc được trạng thái Hangfire: " + ex.Message)); }
    }
}

public class BackupHealthCheck(AppDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        var last = await db.BackupJobs.AsNoTracking().Where(b => b.Status == "Succeeded" && b.Kind != "DemoBaseline").OrderByDescending(b => b.StartedAt).FirstOrDefaultAsync(ct);
        if (last is null) return HealthCheckResult.Degraded("Chưa có bản sao lưu nào");
        var age = DateTime.UtcNow - last.StartedAt;
        var desc = $"Lần gần nhất {last.StartedAt.AddHours(7):dd/MM/yyyy HH:mm} ({last.Kind})";
        return age < TimeSpan.FromHours(26) ? HealthCheckResult.Healthy(desc) : HealthCheckResult.Degraded(desc + " — quá 26 giờ");
    }
}

public class DiskHealthCheck(IConfiguration cfg) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            var dir = Path.GetFullPath(cfg["Backup:Dir"] ?? "/backups");
            var d = new DriveInfo(Path.GetPathRoot(Directory.Exists(dir) ? dir : AppContext.BaseDirectory)!);
            var pct = 100.0 * d.AvailableFreeSpace / d.TotalSize;
            var data = new Dictionary<string, object> { ["free"] = d.AvailableFreeSpace, ["total"] = d.TotalSize };
            var desc = $"Còn trống {d.AvailableFreeSpace / 1073741824.0:0.0} GB / {d.TotalSize / 1073741824.0:0.0} GB ({pct:0}%)";
            return Task.FromResult(pct >= 10 ? HealthCheckResult.Healthy(desc, data) : HealthCheckResult.Degraded(desc + " — sắp đầy", data: data));
        }
        catch (Exception ex) { return Task.FromResult(HealthCheckResult.Degraded("Không đọc được dung lượng đĩa: " + ex.Message)); }
    }
}
