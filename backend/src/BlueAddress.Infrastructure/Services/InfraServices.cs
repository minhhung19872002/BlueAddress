using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using BlueAddress.Application.Common;
using BlueAddress.Domain;
using BlueAddress.Infrastructure.Persistence;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using Minio;
using Minio.DataModel.Args;

namespace BlueAddress.Infrastructure.Services;

public class StorageOptions
{
    public string Endpoint { get; set; } = "localhost:9000";
    public string AccessKey { get; set; } = "minioadmin";
    public string SecretKey { get; set; } = "minioadmin";
    public string Bucket { get; set; } = "blueaddress";
    public bool UseSsl { get; set; }
}

/// <summary>MinIO (S3-compatible) object storage — files stay on the owner's server.</summary>
public class MinioStorage(StorageOptions opt, ILogger<MinioStorage> log) : IFileStorage
{
    private readonly IMinioClient _c = new MinioClient().WithEndpoint(opt.Endpoint).WithCredentials(opt.AccessKey, opt.SecretKey).WithSSL(opt.UseSsl).Build();
    private bool _ensured;

    private async Task Ensure(CancellationToken ct)
    {
        if (_ensured) return;
        if (!await _c.BucketExistsAsync(new BucketExistsArgs().WithBucket(opt.Bucket), ct))
            await _c.MakeBucketAsync(new MakeBucketArgs().WithBucket(opt.Bucket), ct);
        _ensured = true;
    }

    public async Task PutAsync(string key, Stream data, string contentType, CancellationToken ct = default)
    {
        await Ensure(ct);
        if (!data.CanSeek) { var ms = new MemoryStream(); await data.CopyToAsync(ms, ct); ms.Position = 0; data = ms; }
        await _c.PutObjectAsync(new PutObjectArgs().WithBucket(opt.Bucket).WithObject(key).WithStreamData(data).WithObjectSize(data.Length - data.Position).WithContentType(contentType), ct);
    }

    public async Task<Stream> GetAsync(string key, CancellationToken ct = default)
    {
        await Ensure(ct);
        var ms = new MemoryStream();
        await _c.GetObjectAsync(new GetObjectArgs().WithBucket(opt.Bucket).WithObject(key).WithCallbackStream(s => s.CopyTo(ms)), ct);
        ms.Position = 0;
        return ms;
    }

    public async Task DeleteAsync(string key, CancellationToken ct = default)
    {
        await Ensure(ct);
        await _c.RemoveObjectAsync(new RemoveObjectArgs().WithBucket(opt.Bucket).WithObject(key), ct);
    }

    public async Task<bool> HealthAsync(CancellationToken ct = default)
    {
        try { await Ensure(ct); return true; }
        catch (Exception ex) { log.LogWarning(ex, "MinIO health failed"); _ensured = false; return false; }
    }

    public async IAsyncEnumerable<string> ListAsync(string prefix = "", [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        await Ensure(ct);
        await foreach (var item in _c.ListObjectsEnumAsync(new ListObjectsArgs().WithBucket(opt.Bucket).WithPrefix(prefix).WithRecursive(true), ct))
            if (!item.IsDir) yield return item.Key;
    }
}

/// <summary>Filesystem storage used by tests and when MinIO is not configured.</summary>
public class LocalFileStorage(string root) : IFileStorage
{
    private string P(string key) { var p = Path.Combine(root, key.Replace('/', Path.DirectorySeparatorChar)); Directory.CreateDirectory(Path.GetDirectoryName(p)!); return p; }
    public async Task PutAsync(string key, Stream data, string contentType, CancellationToken ct = default) { await using var f = File.Create(P(key)); await data.CopyToAsync(f, ct); }
    public Task<Stream> GetAsync(string key, CancellationToken ct = default) => File.Exists(P(key)) ? Task.FromResult<Stream>(File.OpenRead(P(key))) : throw new NotFoundException("Không tìm thấy tệp");
    public Task DeleteAsync(string key, CancellationToken ct = default) { if (File.Exists(P(key))) File.Delete(P(key)); return Task.CompletedTask; }
    public Task<bool> HealthAsync(CancellationToken ct = default) => Task.FromResult(true);
    public async IAsyncEnumerable<string> ListAsync(string prefix = "", [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        await Task.CompletedTask;
        if (!Directory.Exists(root)) yield break;
        foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var key = Path.GetRelativePath(root, f).Replace(Path.DirectorySeparatorChar, '/');
            if (key.StartsWith(prefix, StringComparison.Ordinal)) yield return key;
        }
    }
}

/// <summary>SignalR hub for TB-01 notifications and dashboard refresh (BC-01).</summary>
[Microsoft.AspNetCore.Authorization.Authorize]
public class NotificationHub : Hub
{
    public override async Task OnConnectedAsync()
    {
        var uid = Context.User?.FindFirst("sub")?.Value;
        if (uid is not null) await Groups.AddToGroupAsync(Context.ConnectionId, "u:" + uid);
        await Groups.AddToGroupAsync(Context.ConnectionId, "all");
        await base.OnConnectedAsync();
    }
}

public class Notifier(AppDbContext db, IHubContext<NotificationHub> hub) : INotifier
{
    public async Task NotifyAsync(IEnumerable<Guid> userIds, string title, string? body, string? link, string type = "info", CancellationToken ct = default)
    {
        var ids = userIds.Distinct().ToList();
        if (ids.Count == 0) return;
        var now = DateTime.UtcNow;
        var items = ids.Select(u => new Notification { UserId = u, Title = title, Body = body, Link = link, Type = type, CreatedAt = now }).ToList();
        db.Notifications.AddRange(items);
        await db.SaveChangesAsync(ct);
        foreach (var n in items)
        {
            try { await hub.Clients.Group("u:" + n.UserId).SendAsync("notification", new { n.Id, n.Title, n.Body, n.Link, n.Type, n.CreatedAt }, ct); }
            catch { /* realtime is best-effort */ }
        }
    }

    public async Task BroadcastAsync(string topic, object? payload = null)
    {
        try { await hub.Clients.Group("all").SendAsync("changed", new { topic, payload }); } catch { /* best-effort */ }
    }
}

/// <summary>Demo INotificationChannel: logs the message (replace with SMS / Zalo / SMTP provider).</summary>
public class LogNotificationChannel(ILogger<LogNotificationChannel> log) : INotificationChannel
{
    public Task SendAsync(string to, string subject, string body, CancellationToken ct = default)
    {
        // Recipient is PII (phone / email): never log it in clear.
        log.LogInformation("[NotificationChannel] to={To} subject={Subject} body={Body}", to.Contains('@') ? "***" + to[to.IndexOf('@')..] : VnText.MaskPhone(to), subject, body);
        return Task.CompletedTask;
    }
}

/// <summary>OSRM self-hosted routing with Vietnamese step instructions. Falls back to straight line when OSRM is unavailable.</summary>
public class OsrmRoutingProvider(HttpClient http, ILogger<OsrmRoutingProvider> log) : IRoutingProvider
{
    public async Task<RouteResult?> RouteAsync(double fromLng, double fromLat, double toLng, double toLat, string profile, CancellationToken ct = default)
    {
        var p = profile == "foot" ? "foot" : "driving";
        var url = string.Create(CultureInfo.InvariantCulture, $"route/v1/{p}/{fromLng},{fromLat};{toLng},{toLat}?overview=full&geometries=geojson&steps=true");
        try
        {
            using var res = await http.GetAsync(url, ct);
            if (!res.IsSuccessStatusCode) throw new HttpRequestException(res.StatusCode.ToString());
            var doc = await res.Content.ReadFromJsonAsync<JsonElement>(ct);
            var route = doc.GetProperty("routes")[0];
            var coords = route.GetProperty("geometry").GetProperty("coordinates").EnumerateArray()
                .Select(c => new[] { c[0].GetDouble(), c[1].GetDouble() }).ToArray();
            var steps = new List<RouteStep>();
            foreach (var leg in route.GetProperty("legs").EnumerateArray())
                foreach (var st in leg.GetProperty("steps").EnumerateArray())
                {
                    var man = st.GetProperty("maneuver");
                    var loc = man.GetProperty("location");
                    steps.Add(new RouteStep(Instruction(man, st.TryGetProperty("name", out var nm) ? nm.GetString() : null, st.GetProperty("distance").GetDouble()),
                        st.GetProperty("distance").GetDouble(), st.GetProperty("duration").GetDouble(), [loc[0].GetDouble(), loc[1].GetDouble()]));
                }
            return new RouteResult(route.GetProperty("distance").GetDouble(), route.GetProperty("duration").GetDouble(), coords, steps, "OSRM");
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "OSRM unavailable, returning straight-line fallback");
            var d = Application.Numbering.GeoMath.DistanceM(fromLng, fromLat, toLng, toLat);
            return new RouteResult(d, d / (p == "foot" ? 1.3 : 8.3), [[fromLng, fromLat], [toLng, toLat]],
                [new RouteStep($"Đi thẳng khoảng {d:0} m đến điểm đến (máy chủ chỉ đường tạm thời không khả dụng — đường chim bay)", d, d / 8.3, [fromLng, fromLat])], "Đường thẳng (dự phòng)");
        }
    }

    public async Task<bool> HealthAsync(CancellationToken ct = default)
    {
        try { using var r = await http.GetAsync("route/v1/driving/106.41,10.53;106.42,10.54?overview=false", ct); return r.IsSuccessStatusCode; }
        catch { return false; }
    }

    private static string Instruction(JsonElement man, string? name, double dist)
    {
        var type = man.GetProperty("type").GetString();
        var mod = man.TryGetProperty("modifier", out var m) ? m.GetString() : null;
        var road = string.IsNullOrWhiteSpace(name) ? "" : $" vào {name}";
        var dir = mod switch
        {
            "left" => "Rẽ trái", "right" => "Rẽ phải", "slight left" => "Chếch sang trái", "slight right" => "Chếch sang phải",
            "sharp left" => "Rẽ gắt sang trái", "sharp right" => "Rẽ gắt sang phải", "uturn" => "Quay đầu", _ => "Đi thẳng",
        };
        return type switch
        {
            "depart" => $"Xuất phát{(string.IsNullOrWhiteSpace(name) ? "" : $" trên {name}")}, đi {dist:0} m",
            "arrive" => "Đã đến nơi",
            "roundabout" or "rotary" => $"Vào vòng xuyến, ra ở lối {(man.TryGetProperty("exit", out var ex) ? ex.GetInt32() : 1)}{road}",
            "merge" => $"Nhập làn{road}, đi {dist:0} m",
            "fork" => $"{dir} ở ngã ba{road}, đi {dist:0} m",
            "end of road" => $"Cuối đường, {dir.ToLower()}{road}, đi {dist:0} m",
            _ => $"{dir}{road}, đi {dist:0} m",
        };
    }
}
