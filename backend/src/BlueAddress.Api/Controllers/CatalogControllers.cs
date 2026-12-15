using System.Text.Json;
using BlueAddress.Api.Infrastructure;
using BlueAddress.Application.Common;
using BlueAddress.Application.Features.Geo;
using BlueAddress.Domain;
using BlueAddress.Infrastructure.Export;
using BlueAddress.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Features;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO.Converters;

namespace BlueAddress.Api.Controllers;

public record AdminUnitUpsert(string Code, string Name, AdminLevel Level, Guid? ParentId, int? Population, int? HouseholdCount, int SortOrder, MultiPolygon? Boundary);

/// <summary>DM-01 Đơn vị hành chính (cây Tỉnh → Xã/Phường → Ấp/Khu phố), ranh giới GeoJSON.</summary>
[ApiController, Route("api/v1/admin-units")]
public class AdminUnitsController(AppDbContext db) : ControllerBase
{
    [HttpGet, AllowAnonymous]
    public async Task<object> List(CancellationToken ct) => await db.AdminUnits.AsNoTracking().OrderBy(a => a.Level).ThenBy(a => a.SortOrder).ThenBy(a => a.Name)
        .Select(a => new { a.Id, a.Code, a.Name, Level = a.Level.ToString(), a.ParentId, a.SortOrder, a.Population, a.HouseholdCount, HasBoundary = a.Boundary != null }).ToListAsync(ct);

    /// <summary>Ranh giới dạng GeoJSON FeatureCollection (bản đồ chuyên đề).</summary>
    [HttpGet("boundaries"), AllowAnonymous]
    public async Task<IActionResult> Boundaries([FromQuery] AdminLevel level = AdminLevel.Hamlet, CancellationToken ct = default)
    {
        var list = await db.AdminUnits.AsNoTracking().Where(a => a.Level == level && a.Boundary != null).OrderBy(a => a.SortOrder).ToListAsync(ct);
        var fc = new FeatureCollection();
        foreach (var a in list)
            fc.Add(new Feature(a.Boundary, new AttributesTable { { "id", a.Id }, { "code", a.Code }, { "name", a.Name }, { "population", a.Population ?? 0 }, { "households", a.HouseholdCount ?? 0 } }));
        return GeoJson(fc);
    }

    /// <summary>Khu phố chứa một tọa độ (tự điền khu phố khi lập hồ sơ).</summary>
    [HttpGet("locate"), Authorize]
    public async Task<object?> Locate([FromQuery] double lng, [FromQuery] double lat, CancellationToken ct)
    {
        var p = Application.Numbering.GeoMath.Pt(lng, lat);
        return await db.AdminUnits.AsNoTracking().Where(a => a.Level == AdminLevel.Hamlet && a.Boundary != null && a.Boundary.Contains(p))
            .Select(a => new { a.Id, a.Code, a.Name, a.ParentId }).FirstOrDefaultAsync(ct);
    }

    [HttpPost, HasPermission(Perms.AdminUnitsManage)]
    public async Task<object> Create(AdminUnitUpsert req, CancellationToken ct)
    {
        if (await db.AdminUnits.IgnoreQueryFilters().AnyAsync(a => a.Code == req.Code, ct)) throw new BusinessException("ADMINUNIT_EXISTS", "Mã đơn vị đã tồn tại");
        var a = new AdminUnit { Code = req.Code.Trim(), Name = req.Name.Trim(), Level = req.Level, ParentId = req.ParentId, Population = req.Population, HouseholdCount = req.HouseholdCount, SortOrder = req.SortOrder, Boundary = Fix(req.Boundary) };
        db.AdminUnits.Add(a); await db.SaveChangesAsync(ct);
        return new { a.Id };
    }

    [HttpPut("{id:guid}"), HasPermission(Perms.AdminUnitsManage)]
    public async Task<IActionResult> Update(Guid id, AdminUnitUpsert req, CancellationToken ct)
    {
        var a = await db.AdminUnits.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        a.Code = req.Code.Trim(); a.Name = req.Name.Trim(); a.Level = req.Level; a.ParentId = req.ParentId; a.Population = req.Population;
        a.HouseholdCount = req.HouseholdCount; a.SortOrder = req.SortOrder;
        if (req.Boundary is not null) a.Boundary = Fix(req.Boundary);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>Cập nhật ranh giới (vẽ trên bản đồ hoặc nhập GeoJSON).</summary>
    [HttpPut("{id:guid}/boundary"), HasPermission(Perms.AdminUnitsManage)]
    public async Task<IActionResult> SetBoundary(Guid id, [FromBody] JsonElement geojson, CancellationToken ct)
    {
        var a = await db.AdminUnits.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        a.Boundary = Fix(ParseArea(geojson));
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpDelete("{id:guid}"), HasPermission(Perms.AdminUnitsManage)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        if (await db.AdminUnits.AnyAsync(a => a.ParentId == id, ct)) throw new BusinessException("ADMINUNIT_HAS_CHILDREN", "Đơn vị còn đơn vị cấp dưới");
        if (await db.Houses.IgnoreQueryFilters().AnyAsync(h => !h.IsDeleted && (h.HamletId == id || h.CommuneId == id), ct)) throw new BusinessException("ADMINUNIT_IN_USE", "Đơn vị đang có hồ sơ số nhà");
        var a = await db.AdminUnits.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        db.AdminUnits.Remove(a); await db.SaveChangesAsync(ct);
        return NoContent();
    }

    public static MultiPolygon? ParseArea(JsonElement e)
    {
        var opts = new JsonSerializerOptions { Converters = { new GeoJsonConverterFactory() } };
        Geometry? g = e.TryGetProperty("type", out var t) && t.GetString() == "Feature" ? e.Deserialize<IFeature>(opts)?.Geometry : e.Deserialize<Geometry>(opts);
        return g switch
        {
            MultiPolygon mp => mp,
            Polygon p => new MultiPolygon([p], p.Factory),
            _ => throw new BusinessException("GEOMETRY_INVALID", "Ranh giới phải là Polygon hoặc MultiPolygon"),
        };
    }

    private static MultiPolygon? Fix(MultiPolygon? g)
    {
        if (g is null) return null;
        g.SRID = 4326;
        if (!g.IsValid) { var b = g.Buffer(0); g = b as MultiPolygon ?? (b is Polygon p ? new MultiPolygon([p], g.Factory) : g); g.SRID = 4326; }
        return g;
    }

    private static IActionResult GeoJson(object fc)
    {
        var opts = new JsonSerializerOptions { Converters = { new GeoJsonConverterFactory() } };
        return new ContentResult { Content = JsonSerializer.Serialize(fc, opts), ContentType = "application/geo+json; charset=utf-8" };
    }
}

public record StreetUpsert(string Code, string Name, StreetType Type, Guid? ParentStreetId, Guid? AdminUnitId, string? StartPointName, string? EndPointName,
    LineString? Geometry, string? NumberingDirection, Side OddSide, NumberingMethod NumberingMethod, double? DistanceUnitM, double? WidthM,
    List<string>? Aliases, List<Guid>? HamletIds, string? Status);

/// <summary>DM-02 Đường/phố, hẻm/ngõ; DM-03 Số hóa tuyến (vẽ, sửa đỉnh, đảo chiều).</summary>
[ApiController, Route("api/v1/streets")]
public class StreetsController(AppDbContext db, ICurrentUser me) : ControllerBase
{
    public class StreetQuery : PageQuery
    {
        public StreetType? Type { get; set; }
        public Guid? HamletId { get; set; }
        public Guid? ParentStreetId { get; set; }
        public bool? HasGeometry { get; set; }
    }

    private IQueryable<Street> Filter(StreetQuery q)
    {
        var s = db.Streets.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q.Q)) { var k = "%" + q.Q.Trim() + "%"; s = s.Where(x => EF.Functions.ILike(x.Name, k) || EF.Functions.ILike(x.Code, k) || x.Aliases.Any(a => EF.Functions.ILike(a, k))); }
        if (q.Type is not null) s = s.Where(x => x.Type == q.Type);
        if (q.HamletId is not null) s = s.Where(x => x.Hamlets.Any(h => h.HamletId == q.HamletId));
        if (q.ParentStreetId is not null) s = s.Where(x => x.ParentStreetId == q.ParentStreetId);
        if (q.HasGeometry is not null) s = s.Where(x => (x.Geometry != null) == q.HasGeometry);
        return s;
    }

    [HttpGet, HasPermission(Perms.StreetsView)]
    public async Task<PagedResult<object>> List([FromQuery] StreetQuery qp, CancellationToken ct)
    {
        var s = Filter(qp).SortBy(qp.Sort, qp.Desc, nameof(Street.Name), nameof(Street.Name), nameof(Street.Code), nameof(Street.LengthM), nameof(Street.Type));
        var total = await s.CountAsync(ct);
        var items = await s.Skip(qp.Skip).Take(qp.Size).Select(x => new
        {
            x.Id, x.Code, x.Name, Type = x.Type.ToString(), x.ParentStreetId, ParentStreet = x.ParentStreet!.Name, x.StartPointName, x.EndPointName, x.LengthM,
            OddSide = x.OddSide.ToString(), NumberingMethod = x.NumberingMethod.ToString(), x.WidthM, x.Aliases, x.Status, HasGeometry = x.Geometry != null,
            HamletIds = x.Hamlets.Select(h => h.HamletId),
            HouseCount = db.Houses.Count(h => h.StreetId == x.Id),
            NumberedCount = db.Houses.Count(h => h.StreetId == x.Id && h.NumberStatus == NumberStatus.HasNumber),
            PlateInstalledCount = db.Houses.Count(h => h.StreetId == x.Id && h.PlateStatus == PlateStatus.Installed),
        }).ToListAsync(ct);
        return new PagedResult<object>(items, total, qp.Page, qp.Size);
    }

    /// <summary>Danh sách rút gọn cho ô chọn tuyến.</summary>
    [HttpGet("lite"), Authorize]
    public async Task<object> Lite(CancellationToken ct) => await db.Streets.AsNoTracking().OrderBy(s => s.Name)
        .Select(s => new { s.Id, s.Code, s.Name, Type = s.Type.ToString(), s.ParentStreetId, OddSide = s.OddSide.ToString(), s.Aliases }).ToListAsync(ct);

    [HttpGet("export"), HasPermission(Perms.StreetsView)]
    public async Task<IActionResult> Export([FromQuery] StreetQuery qp, CancellationToken ct)
    {
        var rows = await Filter(qp).OrderBy(s => s.Name).Select(x => new { x.Code, x.Name, x.Type, x.StartPointName, x.EndPointName, x.LengthM, x.OddSide, Houses = db.Houses.Count(h => h.StreetId == x.Id), Numbered = db.Houses.Count(h => h.StreetId == x.Id && h.NumberStatus == NumberStatus.HasNumber) }).ToListAsync(ct);
        var cols = new ExcelColumn<(string Code, string Name, string Type, string? Start, string? End, double? Len, string Odd, int Houses, int Numbered)>[]
        {
            new("code", "Mã", r => r.Code), new("name", "Tên", r => r.Name, 30), new("type", "Loại", r => r.Type), new("start", "Điểm đầu", r => r.Start, 24), new("end", "Điểm cuối", r => r.End, 24),
            new("len", "Chiều dài (m)", r => r.Len), new("odd", "Bên số lẻ", r => r.Odd), new("houses", "Số nhà đã khảo sát", r => r.Houses), new("numbered", "Đã đánh số", r => r.Numbered),
        };
        var file = ExcelExport.Build("TuyenDuong", "DANH MỤC ĐƯỜNG, HẺM", cols, rows.Select(r => (r.Code, r.Name, EnumLabels.Label(r.Type), r.StartPointName, r.EndPointName, r.LengthM, EnumLabels.Label(r.OddSide), r.Houses, r.Numbered)));
        return File(file, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "tuyen-duong.xlsx");
    }

    [HttpGet("{id:guid}"), HasPermission(Perms.StreetsView)]
    public async Task<object> Get(Guid id, CancellationToken ct)
    {
        var s = await db.Streets.AsNoTracking().Include(x => x.Hamlets).Include(x => x.ParentStreet).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        return new
        {
            s.Id, s.Code, s.Name, Type = s.Type.ToString(), s.ParentStreetId, ParentStreet = s.ParentStreet?.Name, s.AdminUnitId, s.StartPointName, s.EndPointName,
            s.Geometry, s.LengthM, s.NumberingDirection, OddSide = s.OddSide.ToString(), NumberingMethod = s.NumberingMethod.ToString(), s.DistanceUnitM, s.WidthM, s.Aliases, s.Status, s.Version,
            HamletIds = s.Hamlets.Select(h => h.HamletId),
            HouseCount = await db.Houses.CountAsync(h => h.StreetId == id, ct),
        };
    }

    [HttpPost, HasPermission(Perms.StreetsManage)]
    public async Task<object> Create(StreetUpsert req, CancellationToken ct)
    {
        var commune = req.AdminUnitId ?? me.CommuneId ?? await db.AdminUnits.Where(a => a.Level == AdminLevel.Commune).Select(a => (Guid?)a.Id).FirstOrDefaultAsync(ct)
            ?? throw new BusinessException("STREET_COMMUNE_REQUIRED", "Chưa xác định xã/phường của tuyến");
        if (await db.Streets.AnyAsync(s => s.AdminUnitId == commune && s.Code == req.Code, ct)) throw new BusinessException("STREET_CODE_EXISTS", "Mã tuyến đã tồn tại");
        var s = new Street { AdminUnitId = commune };
        Apply(s, req);
        db.Streets.Add(s);
        await db.SaveChangesAsync(ct);
        return new { s.Id };
    }

    [HttpPut("{id:guid}"), HasPermission(Perms.StreetsManage)]
    public async Task<IActionResult> Update(Guid id, StreetUpsert req, CancellationToken ct)
    {
        var s = await db.Streets.Include(x => x.Hamlets).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        if (req.ParentStreetId == id) throw new BusinessException("VALIDATION", "Đường cha không hợp lệ");
        var geomChanged = req.Geometry is not null && (s.Geometry is null || !s.Geometry.EqualsExact(req.Geometry));
        if (req.Geometry is not null && !me.Has(Perms.StreetsEditGeometry) && geomChanged) throw new ForbiddenException("Bạn không có quyền số hóa hình học tuyến");
        var oddChanged = s.OddSide != req.OddSide;
        Apply(s, req);
        db.StreetHamlets.RemoveRange(s.Hamlets.Where(h => req.HamletIds?.Contains(h.HamletId) != true));
        foreach (var hid in (req.HamletIds ?? []).Where(h => s.Hamlets.All(x => x.HamletId != h))) db.StreetHamlets.Add(new StreetHamlet { StreetId = id, HamletId = hid });
        if (geomChanged || oddChanged) await RecomputeHouses(s, ct);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>DM-03: cập nhật hình học tuyến (LineString GeoJSON, vẽ theo hướng đánh số).</summary>
    [HttpPut("{id:guid}/geometry"), HasPermission(Perms.StreetsEditGeometry)]
    public async Task<object> SetGeometry(Guid id, [FromBody] LineString? geometry, CancellationToken ct)
    {
        var s = await db.Streets.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        if (geometry is not null && geometry.NumPoints < 2) throw new BusinessException("GEOMETRY_INVALID", "Tuyến phải có ít nhất 2 điểm");
        if (geometry is not null) geometry.SRID = 4326;
        s.Geometry = geometry;
        s.LengthM = HouseGeo.StreetLength(geometry);
        var n = await RecomputeHouses(s, ct);
        await db.SaveChangesAsync(ct);
        return new { s.LengthM, housesRecomputed = n };
    }

    /// <summary>DM-03: Đảo chiều tuyến (đổi hướng đánh số). Tính lại khoảng cách và bên đường của các nhà.</summary>
    [HttpPost("{id:guid}/reverse"), HasPermission(Perms.StreetsEditGeometry)]
    public async Task<object> Reverse(Guid id, CancellationToken ct)
    {
        var s = await db.Streets.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        if (s.Geometry is null) throw new BusinessException("GEOMETRY_MISSING", "Tuyến chưa có hình học");
        s.Geometry = (LineString)s.Geometry.Reverse();
        s.Geometry.SRID = 4326;
        (s.StartPointName, s.EndPointName) = (s.EndPointName, s.StartPointName);
        var n = await RecomputeHouses(s, ct);
        await db.SaveChangesAsync(ct);
        return new { housesRecomputed = n };
    }

    [HttpDelete("{id:guid}"), HasPermission(Perms.StreetsManage)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        if (await db.Houses.AnyAsync(h => h.StreetId == id, ct)) throw new BusinessException("STREET_IN_USE", "Tuyến đang có hồ sơ số nhà, không thể xóa");
        var s = await db.Streets.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        db.Streets.Remove(s); await db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>
    /// DM-03: nhập tuyến từ GeoJSON (OSM/Overpass qua tools/osm-streets-import, hoặc tệp GIS). Gộp các đoạn cùng tên thành một tuyến,
    /// cập nhật tuyến đã có (theo OsmId hoặc tên) và tạo tuyến mới. dryRun=true chỉ trả về kết quả dự kiến.
    /// </summary>
    [HttpPost("import-geojson"), HasPermission(Perms.StreetsManage), RequestSizeLimit(100_000_000)]
    public async Task<object> ImportGeoJson(IFormFile file, [FromQuery] bool dryRun = false, [FromQuery] bool overwriteGeometry = false, CancellationToken ct = default)
    {
        using var sr = new StreamReader(file.OpenReadStream());
        var json = await sr.ReadToEndAsync(ct);
        var opts = new JsonSerializerOptions { Converters = { new GeoJsonConverterFactory() } };
        FeatureCollection fc;
        try { fc = JsonSerializer.Deserialize<FeatureCollection>(json, opts) ?? new FeatureCollection(); }
        catch (Exception e) { throw new BusinessException("GEOJSON_INVALID", "Tệp GeoJSON không hợp lệ: " + e.Message); }
        var commune = me.CommuneId ?? await db.AdminUnits.Where(a => a.Level == AdminLevel.Commune).Select(a => (Guid?)a.Id).FirstOrDefaultAsync(ct)
            ?? throw new BusinessException("STREET_COMMUNE_REQUIRED", "Chưa có xã/phường");
        var groups = new Dictionary<string, (string Name, List<LineString> Lines, string? OsmId, string? Highway)>();
        var skipped = 0;
        foreach (var f in fc)
        {
            var name = f.Attributes?.GetOptionalValue("name")?.ToString()?.Trim();
            var lines = f.Geometry switch { LineString l => [l], MultiLineString ml => ml.Geometries.Cast<LineString>().ToList(), _ => new List<LineString>() };
            if (string.IsNullOrWhiteSpace(name) || lines.Count == 0) { skipped++; continue; }
            var key = VnText.StreetKey(name);
            var osm = f.Attributes?.GetOptionalValue("@id")?.ToString() ?? f.Attributes?.GetOptionalValue("osm_id")?.ToString() ?? f.Attributes?.GetOptionalValue("id")?.ToString();
            if (!groups.TryGetValue(key, out var g)) groups[key] = g = (VnText.Nfc(name), [], osm, f.Attributes?.GetOptionalValue("highway")?.ToString());
            g.Lines.AddRange(lines);
        }
        var existing = await db.Streets.Where(s => s.AdminUnitId == commune).ToListAsync(ct);
        var created = new List<string>(); var updated = new List<string>(); var unchanged = new List<string>();
        var n = existing.Count;
        foreach (var (key, g) in groups)
        {
            var merged = MergeLines(g.Lines);
            var match = existing.FirstOrDefault(s => (g.OsmId != null && s.OsmId == g.OsmId) || VnText.StreetKey(s.Name) == key || s.Aliases.Any(a => VnText.StreetKey(a) == key));
            if (match is null)
            {
                created.Add(g.Name);
                if (dryRun) continue;
                var type = g.Name.StartsWith("Hẻm", StringComparison.OrdinalIgnoreCase) ? StreetType.Hem : g.Name.StartsWith("Ngõ", StringComparison.OrdinalIgnoreCase) ? StreetType.Ngo : StreetType.Duong;
                var s = new Street { AdminUnitId = commune, Code = $"OSM{++n:000}", Name = g.Name.StartsWith("Đường ", StringComparison.OrdinalIgnoreCase) ? g.Name[6..] : g.Name, Type = type, Geometry = merged, OsmId = g.OsmId, Aliases = [g.Name] };
                s.LengthM = HouseGeo.StreetLength(merged);
                db.Streets.Add(s);
            }
            else if (match.Geometry is null || overwriteGeometry)
            {
                updated.Add(match.Name);
                if (dryRun) continue;
                match.Geometry = merged; match.LengthM = HouseGeo.StreetLength(merged); match.OsmId ??= g.OsmId;
                await RecomputeHouses(match, ct);
            }
            else unchanged.Add(match.Name);
        }
        if (!dryRun) await db.SaveChangesAsync(ct);
        return new { dryRun, features = fc.Count, skipped, created, updated, unchanged };
    }

    /// <summary>Joins OSM way segments end-to-end into one LineString (longest chain wins; remaining pieces are appended by nearest end).</summary>
    private static LineString MergeLines(List<LineString> lines)
    {
        var merger = new NetTopologySuite.Operation.Linemerge.LineMerger();
        foreach (var l in lines) merger.Add(l);
        var merged = merger.GetMergedLineStrings().Cast<LineString>().OrderByDescending(l => l.Length).ToList();
        var coords = merged[0].Coordinates.ToList();
        foreach (var extra in merged.Skip(1))
        {
            var c = extra.Coordinates;
            if (c[0].Distance(coords[^1]) <= c[^1].Distance(coords[^1])) coords.AddRange(c); else coords.AddRange(c.Reverse());
        }
        var gf = Application.Numbering.GeoMath.Factory;
        return gf.CreateLineString(coords.ToArray());
    }

    /// <summary>Lớp tuyến đường GeoJSON (màu theo loại, nhãn tên) trong vùng nhìn.</summary>
    [HttpGet("geojson"), Authorize]
    public async Task<IActionResult> GeoJsonLayer([FromQuery] double? minLng, [FromQuery] double? minLat, [FromQuery] double? maxLng, [FromQuery] double? maxLat, [FromQuery] Guid? id, CancellationToken ct)
    {
        var s = db.Streets.AsNoTracking().Where(x => x.Geometry != null);
        if (id is not null) s = s.Where(x => x.Id == id);
        if (minLng is not null && minLat is not null && maxLng is not null && maxLat is not null)
        {
            var env = GeoMath(minLng.Value, minLat.Value, maxLng.Value, maxLat.Value);
            s = s.Where(x => x.Geometry!.Intersects(env));
        }
        var list = await s.Select(x => new { x.Id, x.Name, x.Code, x.Type, x.Geometry, x.LengthM, x.OddSide }).Take(5000).ToListAsync(ct);
        var fc = new FeatureCollection();
        foreach (var x in list)
            fc.Add(new Feature(x.Geometry, new AttributesTable { { "id", x.Id }, { "name", x.Name }, { "code", x.Code }, { "type", x.Type.ToString() }, { "lengthM", x.LengthM ?? 0 }, { "oddSide", x.OddSide.ToString() } }));
        var opts = new JsonSerializerOptions { Converters = { new GeoJsonConverterFactory() } };
        return Content(JsonSerializer.Serialize(fc, opts), "application/geo+json; charset=utf-8");
    }

    /// <summary>Tuyến gần nhất với một điểm (gợi ý tên đường từ GPS).</summary>
    [HttpGet("nearest"), Authorize]
    public async Task<object> Nearest([FromQuery] double lng, [FromQuery] double lat, [FromQuery] int take = 5, CancellationToken ct = default)
    {
        var p = Application.Numbering.GeoMath.Pt(lng, lat);
        var list = await db.Streets.AsNoTracking().Where(s => s.Geometry != null && s.Geometry.IsWithinDistance(p, 0.003))
            .OrderBy(s => s.Geometry!.Distance(p)).Take(take).Select(s => new { s.Id, s.Name, s.Type, s.Geometry, s.OddSide }).ToListAsync(ct);
        return list.Select(s =>
        {
            var pos = Application.Numbering.GeoMath.Locate(s.Geometry!, p);
            return new { s.Id, s.Name, Type = s.Type.ToString(), pos.DistanceM, pos.ChainageM, Side = pos.Side.ToString(),
                Parity = Application.Numbering.ParityRules.ParityOf(pos.Side, s.OddSide).ToString() };
        }).OrderBy(x => x.DistanceM);
    }

    private static Polygon GeoMath(double minLng, double minLat, double maxLng, double maxLat)
    {
        var gf = Application.Numbering.GeoMath.Factory;
        return gf.CreatePolygon([new(minLng, minLat), new(maxLng, minLat), new(maxLng, maxLat), new(minLng, maxLat), new(minLng, minLat)]);
    }

    private void Apply(Street s, StreetUpsert r)
    {
        if (string.IsNullOrWhiteSpace(r.Name) || string.IsNullOrWhiteSpace(r.Code)) throw new BusinessException("VALIDATION", "Mã và tên tuyến là bắt buộc");
        s.Code = r.Code.Trim(); s.Name = VnText.Nfc(r.Name); s.Type = r.Type; s.ParentStreetId = r.ParentStreetId; s.StartPointName = r.StartPointName; s.EndPointName = r.EndPointName;
        if (r.Geometry is not null) { r.Geometry.SRID = 4326; s.Geometry = r.Geometry; s.LengthM = HouseGeo.StreetLength(r.Geometry); }
        s.NumberingDirection = r.NumberingDirection; s.OddSide = r.OddSide; s.NumberingMethod = r.NumberingMethod; s.DistanceUnitM = r.DistanceUnitM ?? 2;
        s.WidthM = r.WidthM; s.Aliases = r.Aliases?.Where(a => !string.IsNullOrWhiteSpace(a)).Select(VnText.Nfc).Distinct().ToList() ?? []; s.Status = r.Status ?? "Active";
        if (s.Hamlets.Count == 0 && r.HamletIds is not null && db.Entry(s).State == EntityState.Detached)
            s.Hamlets = r.HamletIds.Distinct().Select(h => new StreetHamlet { StreetId = s.Id, HamletId = h }).ToList();
    }

    private async Task<int> RecomputeHouses(Street s, CancellationToken ct)
    {
        var houses = await db.Houses.Where(h => h.StreetId == s.Id).ToListAsync(ct);
        foreach (var h in houses) HouseGeo.Recompute(h, s);
        return houses.Count;
    }
}

public record CatalogUpsert(string Code, string Name, int SortOrder, bool IsActive);
public record StatusUpsert(string Code, string Name, string ColorHex, StatusGroup Group, bool IsFinal, int SortOrder);

/// <summary>DM-04 loại công trình, hiện trạng sử dụng; DM-05 trạng thái hồ sơ kèm màu.</summary>
[ApiController, Route("api/v1/catalogs")]
public class CatalogsController(AppDbContext db) : ControllerBase
{
    [HttpGet("building-types"), Authorize]
    public async Task<object> BuildingTypes(CancellationToken ct) => await db.BuildingTypes.AsNoTracking().OrderBy(x => x.SortOrder).ToListAsync(ct);
    [HttpGet("usage-statuses"), Authorize]
    public async Task<object> UsageStatuses(CancellationToken ct) => await db.UsageStatuses.AsNoTracking().OrderBy(x => x.SortOrder).ToListAsync(ct);
    [HttpGet("record-statuses"), AllowAnonymous]
    public async Task<object> RecordStatuses(CancellationToken ct) => await db.RecordStatuses.AsNoTracking().OrderBy(x => x.SortOrder)
        .Select(x => new { x.Id, x.Code, x.Name, x.ColorHex, Group = x.Group.ToString(), x.IsFinal, x.SortOrder }).ToListAsync(ct);

    [HttpPost("{kind}"), HasPermission(Perms.ListsManage)]
    public async Task<object> Create(string kind, CatalogUpsert req, CancellationToken ct)
    {
        SimpleCatalog e = kind switch { "building-types" => new BuildingType(), "usage-statuses" => new UsageStatus(), _ => throw new NotFoundException() };
        e.Code = req.Code.Trim(); e.Name = req.Name.Trim(); e.SortOrder = req.SortOrder; e.IsActive = req.IsActive;
        db.Add(e); await db.SaveChangesAsync(ct);
        return new { e.Id };
    }

    [HttpPut("{kind}/{id:guid}"), HasPermission(Perms.ListsManage)]
    public async Task<IActionResult> Update(string kind, Guid id, CatalogUpsert req, CancellationToken ct)
    {
        SimpleCatalog e = kind switch
        {
            "building-types" => await db.BuildingTypes.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException(),
            "usage-statuses" => await db.UsageStatuses.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException(),
            _ => throw new NotFoundException(),
        };
        e.Code = req.Code.Trim(); e.Name = req.Name.Trim(); e.SortOrder = req.SortOrder; e.IsActive = req.IsActive;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpDelete("{kind}/{id:guid}"), HasPermission(Perms.ListsManage)]
    public async Task<IActionResult> Delete(string kind, Guid id, CancellationToken ct)
    {
        object? e = kind switch
        {
            "building-types" => await db.BuildingTypes.FirstOrDefaultAsync(x => x.Id == id, ct),
            "usage-statuses" => await db.UsageStatuses.FirstOrDefaultAsync(x => x.Id == id, ct),
            "record-statuses" => await db.RecordStatuses.FirstOrDefaultAsync(x => x.Id == id, ct),
            _ => null,
        };
        if (e is null) throw new NotFoundException();
        if (e is BuildingType && await db.Houses.AnyAsync(h => h.BuildingTypeId == id, ct)) throw new BusinessException("CATALOG_IN_USE", "Giá trị đang được sử dụng, hãy chuyển sang ngừng sử dụng");
        if (e is UsageStatus && await db.Houses.AnyAsync(h => h.UsageStatusId == id, ct)) throw new BusinessException("CATALOG_IN_USE", "Giá trị đang được sử dụng, hãy chuyển sang ngừng sử dụng");
        if (e is RecordStatus && await db.Houses.AnyAsync(h => h.StatusId == id, ct)) throw new BusinessException("CATALOG_IN_USE", "Trạng thái đang được sử dụng");
        db.Remove(e); await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPost("record-statuses"), HasPermission(Perms.ListsManage)]
    public async Task<object> CreateStatus(StatusUpsert req, CancellationToken ct)
    {
        var e = new RecordStatus { Code = req.Code.Trim(), Name = req.Name.Trim(), ColorHex = req.ColorHex, Group = req.Group, IsFinal = req.IsFinal, SortOrder = req.SortOrder };
        db.RecordStatuses.Add(e); await db.SaveChangesAsync(ct);
        return new { e.Id };
    }

    [HttpPut("record-statuses/{id:guid}"), HasPermission(Perms.ListsManage)]
    public async Task<IActionResult> UpdateStatus(Guid id, StatusUpsert req, CancellationToken ct)
    {
        var e = await db.RecordStatuses.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        e.Name = req.Name.Trim(); e.ColorHex = req.ColorHex; e.Group = req.Group; e.IsFinal = req.IsFinal; e.SortOrder = req.SortOrder;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}

public record SignUpsert(Guid StreetId, double Lng, double Lat, StreetSignStatus Status, DateTime? InstalledAt, string? Notes);

/// <summary>Biển tên đường: danh sách, vị trí, tình trạng, ảnh.</summary>
[ApiController, Route("api/v1/street-signs")]
public class StreetSignsController(AppDbContext db) : ControllerBase
{
    [HttpGet, HasPermission(Perms.StreetsView)]
    public async Task<object> List([FromQuery] Guid? streetId, CancellationToken ct)
    {
        var s = db.StreetSigns.AsNoTracking();
        if (streetId is not null) s = s.Where(x => x.StreetId == streetId);
        return await s.OrderBy(x => x.CreatedAt).Select(x => new
        {
            x.Id, x.StreetId, Street = db.Streets.Where(st => st.Id == x.StreetId).Select(st => st.Name).FirstOrDefault(),
            Lng = x.Location != null ? x.Location.X : (double?)null, Lat = x.Location != null ? x.Location.Y : (double?)null,
            Status = x.Status.ToString(), x.InstalledAt, x.Notes, x.PhotoIds,
        }).ToListAsync(ct);
    }

    [HttpPost, HasPermission(Perms.StreetsManage)]
    public async Task<object> Create(SignUpsert r, CancellationToken ct)
    {
        var e = new StreetSign { StreetId = r.StreetId, Location = HouseGeo.ToPoint(r.Lng, r.Lat), Status = r.Status, InstalledAt = r.InstalledAt?.ToUniversalTime(), Notes = r.Notes };
        db.StreetSigns.Add(e); await db.SaveChangesAsync(ct);
        return new { e.Id };
    }

    [HttpPut("{id:guid}"), HasPermission(Perms.StreetsManage)]
    public async Task<IActionResult> Update(Guid id, SignUpsert r, CancellationToken ct)
    {
        var e = await db.StreetSigns.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        e.StreetId = r.StreetId; e.Location = HouseGeo.ToPoint(r.Lng, r.Lat); e.Status = r.Status; e.InstalledAt = r.InstalledAt?.ToUniversalTime(); e.Notes = r.Notes;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpDelete("{id:guid}"), HasPermission(Perms.StreetsManage)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var e = await db.StreetSigns.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        db.StreetSigns.Remove(e); await db.SaveChangesAsync(ct);
        return NoContent();
    }
}
