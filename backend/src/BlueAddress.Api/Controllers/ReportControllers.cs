using BlueAddress.Api.Infrastructure;
using BlueAddress.Application.Common;
using BlueAddress.Application.Features.Houses;
using BlueAddress.Application.Settings;
using BlueAddress.Domain;
using BlueAddress.Infrastructure.Export;
using BlueAddress.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BlueAddress.Api.Controllers;

/// <summary>BC-01 bảng điều khiển, BC-02 báo cáo triển khai và 6 báo cáo theo tiêu chí 15–20 (bảng, biểu đồ, Excel, PDF).</summary>
[ApiController, Route("api/v1/reports")]
public class ReportsController(ReportService svc, ISettingsService settings) : ControllerBase
{
    private static string Stamp => DateTime.UtcNow.AddHours(7).ToString("yyyyMMdd-HHmm");

    [HttpGet("dashboard"), HasPermission(Perms.DashboardView, Perms.ReportView)]
    public Task<object> Dashboard(CancellationToken ct) => svc.DashboardAsync(ct);

    /// <summary>Danh mục báo cáo (khóa + tên) để dựng menu báo cáo.</summary>
    [HttpGet, HasPermission(Perms.ReportView)]
    public object Catalog() => new[]
    {
        new { key = "deployment", code = "BC-02", name = "Báo cáo triển khai (dữ liệu cũ / tạo mới)" },
        new { key = "houses", code = "BC-1", name = "Báo cáo số nhà" },
        new { key = "hamlets", code = "BC-2", name = "Báo cáo theo khu phố" },
        new { key = "streets", code = "BC-3", name = "Báo cáo theo tuyến đường" },
        new { key = "warnings", code = "BC-4", name = "Báo cáo trùng số, sai quy tắc" },
        new { key = "survey", code = "BC-5", name = "Báo cáo tiến độ khảo sát" },
        new { key = "progress", code = "BC-6", name = "Báo cáo tiến độ đánh số và gắn biển" },
    };

    [HttpGet("{key}"), HasPermission(Perms.ReportView)]
    public Task<ReportTable> Get(string key, [FromQuery] ReportQuery qp, CancellationToken ct) => svc.BuildAsync(key, qp, ct);

    [HttpGet("{key}/export"), HasPermission(Perms.ReportExport)]
    public async Task<IActionResult> Export(string key, [FromQuery] ReportQuery qp, [FromQuery] string format = "xlsx", CancellationToken ct = default)
    {
        var t = await svc.BuildAsync(key, qp, ct);
        var unit = (await settings.GetAsync(ct)).UnitName;
        return format == "pdf"
            ? File(ReportExport.Pdf(t, unit), "application/pdf", $"bao-cao-{key}-{Stamp}.pdf")
            : File(ReportExport.Excel(t, unit), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"bao-cao-{key}-{Stamp}.xlsx");
    }
}

/// <summary>Bản đồ: chỉ đường OSRM (tiêu chí 17), tra cứu lân cận BD-03, phân vùng BD-05, bản đồ chuyên đề (tiêu chí 16), xuất lớp dữ liệu (tình huống 12).</summary>
[ApiController, Route("api/v1/map"), Authorize]
public class MapController(MapService svc, ReportService reports, IRoutingProvider routing, ISettingsService settings) : ControllerBase
{
    /// <summary>Chỉ đường; thiếu điểm xuất phát thì đi từ trụ sở UBND (cấu hình OfficeLocation).</summary>
    [HttpGet("route")]
    public async Task<object> Route([FromQuery] double? fromLng, [FromQuery] double? fromLat, [FromQuery] double toLng, [FromQuery] double toLat,
        [FromQuery] string profile = "driving", CancellationToken ct = default)
    {
        var office = (await settings.GetAsync(ct)).OfficeLocation;
        var fl = fromLng ?? office[0];
        var fa = fromLat ?? office[1];
        var r = await routing.RouteAsync(fl, fa, toLng, toLat, profile, ct) ?? throw new BusinessException("ROUTE_NOT_FOUND", "Không tìm được đường đi", 404);
        return new
        {
            r.DistanceM, r.DurationS, r.Coordinates, r.Steps, r.Provider, from = new[] { fl, fa }, to = new[] { toLng, toLat },
            googleMapsUrl = string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"https://www.google.com/maps/dir/?api=1&origin={fa},{fl}&destination={toLat},{toLng}&travelmode={(profile == "foot" ? "walking" : "driving")}"),
        };
    }

    [HttpGet("nearby"), HasPermission(Perms.HouseView)]
    public Task<List<NearbyHouse>> Nearby([FromQuery] double lng, [FromQuery] double lat, [FromQuery] double radius = 500, CancellationToken ct = default)
        => svc.NearbyAsync(lng, lat, radius, ct);

    [HttpGet("zones")]
    public async Task<IActionResult> Zones([FromQuery] CampaignStatus? status, [FromQuery] Guid? campaignId, CancellationToken ct)
        => File(MapService.ToGeoJson(await svc.ZonesAsync(status, campaignId, ct)), "application/geo+json");

    /// <summary>Tỷ lệ % đã khảo sát / đánh số / gắn biển theo khu phố (ghép với /admin-units/boundaries theo id).</summary>
    [HttpGet("choropleth"), HasPermission(Perms.DashboardView, Perms.ReportView, Perms.HouseView)]
    public Task<List<HamletStat>> Choropleth(CancellationToken ct) => reports.HamletStatsAsync(new ReportQuery(), ct);

    [HttpGet("export"), HasPermission(Perms.HouseExport, Perms.ReportExport)]
    public async Task<IActionResult> Export([FromQuery] string layer, [FromQuery] HouseFilter listQuery, [FromQuery] string format = "geojson", CancellationToken ct = default)
    {
        var fc = await svc.LayerAsync(layer, listQuery, ct);
        var stamp = DateTime.UtcNow.AddHours(7).ToString("yyyyMMdd-HHmm");
        return format == "kml"
            ? File(MapService.ToKml(fc, $"BlueAddress – {layer}"), "application/vnd.google-earth.kml+xml", $"lop-{layer}-{stamp}.kml")
            : File(MapService.ToGeoJson(fc), "application/geo+json", $"lop-{layer}-{stamp}.geojson");
    }
}
