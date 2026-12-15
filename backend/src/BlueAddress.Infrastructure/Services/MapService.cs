using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml;
using BlueAddress.Application.Common;
using BlueAddress.Application.Features.Houses;
using BlueAddress.Domain;
using BlueAddress.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Features;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO.Converters;

namespace BlueAddress.Infrastructure.Services;

public record NearbyHouse(Guid Id, string HouseCode, string? CurrentNumber, string? NewAddress, string? Street, string? OwnerName, string NumberStatus, string? Color, double Lng, double Lat, double DistanceM);

/// <summary>BD-03 tra cứu lân cận, BD-05 phân vùng / tuyến của đợt, xuất dữ liệu bản đồ (tình huống 12).</summary>
public class MapService(AppDbContext db, HouseQueryService houseQuery)
{
    private sealed record Hit(Guid Id, double D);

    /// <summary>Nhà trong bán kính (m) quanh một điểm, sắp theo khoảng cách. ST_DWithin(geography) dùng index GIST;
    /// danh sách id sau đó đi qua bộ lọc phạm vi QT-06 của EF.</summary>
    public async Task<List<NearbyHouse>> NearbyAsync(double lng, double lat, double radiusM, CancellationToken ct = default)
    {
        radiusM = Math.Clamp(radiusM, 10, 2000);
        var hits = await db.Database.SqlQuery<Hit>($"""
            SELECT h.id AS "Id", ST_Distance(h.location::geography, ST_SetSRID(ST_MakePoint({lng}, {lat}), 4326)::geography) AS "D"
            FROM houses h
            WHERE NOT h.is_deleted AND h.location IS NOT NULL
              AND ST_DWithin(h.location::geography, ST_SetSRID(ST_MakePoint({lng}, {lat}), 4326)::geography, {radiusM})
            ORDER BY 2 LIMIT 500
            """).ToListAsync(ct);
        var ids = hits.Select(h => h.Id).ToList();
        var rows = await db.Houses.AsNoTracking().Where(h => ids.Contains(h.Id)).Select(h => new
        {
            h.Id, h.HouseCode, h.CurrentNumber, h.NewAddress, Street = h.Street != null ? h.Street.Name : h.RawStreetName, h.OwnerName, h.NumberStatus,
            Color = h.Status != null ? h.Status.ColorHex : null, X = h.Location!.X, Y = h.Location.Y,
        }).ToDictionaryAsync(h => h.Id, ct);
        return hits.Where(h => rows.ContainsKey(h.Id)).Select(h =>
        {
            var r = rows[h.Id];
            return new NearbyHouse(r.Id, r.HouseCode, r.CurrentNumber, r.NewAddress, r.Street, r.OwnerName, r.NumberStatus.ToString(), r.Color, r.X, r.Y, Math.Round(h.D, 1));
        }).ToList();
    }

    /// <summary>BD-05: phân vùng và tuyến của các đợt (mặc định đang triển khai), kèm cán bộ phụ trách và tiến độ.</summary>
    public async Task<FeatureCollection> ZonesAsync(CampaignStatus? status, Guid? campaignId, CancellationToken ct = default)
    {
        var camps = db.Campaigns.AsNoTracking();
        camps = campaignId is { } cid ? camps.Where(c => c.Id == cid) : camps.Where(c => c.Status == (status ?? CampaignStatus.Running));
        var cs = await camps.Select(c => new { c.Id, c.Name, c.Type }).ToListAsync(ct);
        var cIds = cs.Select(c => c.Id).ToList();
        var zones = await db.Zones.AsNoTracking().Include(z => z.Streets).Where(z => cIds.Contains(z.CampaignId)).ToListAsync(ct);
        var tasks = await db.FieldTasks.AsNoTracking().Where(t => cIds.Contains(t.CampaignId) && t.ZoneId != null)
            .Select(t => new { t.ZoneId, t.QuotaHouses, t.Status, Assignee = t.Assignee != null ? t.Assignee.FullName : null, Done = db.FieldTaskHouses.Count(h => h.TaskId == t.Id) })
            .ToListAsync(ct);
        var streetIds = zones.SelectMany(z => z.Streets.Select(s => s.StreetId)).Distinct().ToList();
        var streets = await db.Streets.AsNoTracking().Where(s => streetIds.Contains(s.Id) && s.Geometry != null).ToDictionaryAsync(s => s.Id, ct);
        var fc = new FeatureCollection();
        foreach (var z in zones)
        {
            var c = cs.First(x => x.Id == z.CampaignId);
            var zt = tasks.Where(t => t.ZoneId == z.Id).ToList();
            var quota = zt.Sum(t => t.QuotaHouses);
            var done = zt.Sum(t => t.Done);
            var attrs = new AttributesTable
            {
                { "kind", "zone" }, { "id", z.Id }, { "name", z.Name }, { "color", z.Color }, { "campaign", c.Name }, { "campaignId", c.Id },
                { "type", c.Type.ToString() }, { "assignees", string.Join(", ", zt.Select(t => t.Assignee).Where(a => a != null).Distinct()) },
                { "progress", quota == 0 ? 0 : Math.Min(100, Math.Round(done * 100.0 / quota)) }, { "done", done }, { "quota", quota },
            };
            if (z.Geometry is not null) fc.Add(new Feature(z.Geometry, attrs));
            foreach (var s in z.Streets.Where(s => streets.ContainsKey(s.StreetId)))
                fc.Add(new Feature(streets[s.StreetId].Geometry, new AttributesTable { { "kind", "street" }, { "name", streets[s.StreetId].Name }, { "color", z.Color }, { "zone", z.Name }, { "campaign", c.Name } }));
        }
        return fc;
    }

    // ---------------- export ----------------

    public async Task<FeatureCollection> LayerAsync(string layer, HouseFilter? f, CancellationToken ct = default)
    {
        var fc = new FeatureCollection();
        switch (layer)
        {
            case "houses":
                var rows = await houseQuery.Query(f ?? new HouseFilter()).Where(h => h.Location != null).Take(50_000).Select(h => new
                {
                    h.Location, h.HouseCode, h.CurrentNumber, h.NewAddress, Street = h.Street != null ? h.Street.Name : h.RawStreetName, Hamlet = h.Hamlet != null ? h.Hamlet.Name : null,
                    h.NumberStatus, h.NumberType, h.PlateStatus, h.ReviewStage, h.OwnerName,
                }).ToListAsync(ct);
                foreach (var r in rows)
                    fc.Add(new Feature(r.Location, new AttributesTable
                    {
                        { "ma_ho_so", r.HouseCode }, { "so_nha", r.CurrentNumber ?? "" }, { "dia_chi", r.NewAddress ?? "" }, { "tuyen", r.Street ?? "" }, { "khu_pho", r.Hamlet ?? "" },
                        { "trang_thai_so", EnumLabels.Label(r.NumberStatus) }, { "loai_so", EnumLabels.Label(r.NumberType) },
                        { "bien_so", r.PlateStatus is { } p ? EnumLabels.Label(p) : "" }, { "giai_doan_duyet", EnumLabels.Label(r.ReviewStage) }, { "chu_ho", r.OwnerName ?? "" },
                    }));
                break;
            case "streets":
                foreach (var s in await db.Streets.AsNoTracking().Where(s => s.Geometry != null).OrderBy(s => s.Name).ToListAsync(ct))
                    fc.Add(new Feature(s.Geometry, new AttributesTable { { "ma", s.Code }, { "ten", s.Name }, { "loai", EnumLabels.Label(s.Type) }, { "chieu_dai_m", Math.Round(s.LengthM ?? 0) }, { "so_le", s.OddSide == Side.Left ? "Trái" : "Phải" } }));
                break;
            case "boundaries":
                foreach (var a in await db.AdminUnits.AsNoTracking().Where(a => a.Boundary != null).OrderBy(a => a.Level).ThenBy(a => a.SortOrder).ToListAsync(ct))
                    fc.Add(new Feature(a.Boundary, new AttributesTable { { "ma", a.Code }, { "ten", a.Name }, { "cap", EnumLabels.Label(a.Level) }, { "dan_so", a.Population ?? 0 }, { "so_ho", a.HouseholdCount ?? 0 } }));
                break;
            case "zones":
                return await ZonesAsync(null, null, ct);
            default:
                throw new BusinessException("LAYER_UNKNOWN", "Lớp dữ liệu không hợp lệ (houses, streets, boundaries, zones)");
        }
        return fc;
    }

    public static byte[] ToGeoJson(FeatureCollection fc) => JsonSerializer.SerializeToUtf8Bytes(fc, new JsonSerializerOptions
    {
        Converters = { new GeoJsonConverterFactory() }, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });

    /// <summary>KML 2.2 (mở được bằng Google Earth / QGIS). Thuộc tính ghi vào ExtendedData.</summary>
    public static byte[] ToKml(FeatureCollection fc, string name)
    {
        var sb = new StringBuilder();
        using (var w = XmlWriter.Create(sb, new XmlWriterSettings { Indent = true, OmitXmlDeclaration = false }))
        {
            w.WriteStartElement("kml", "http://www.opengis.net/kml/2.2");
            w.WriteStartElement("Document");
            w.WriteElementString("name", name);
            foreach (var f in fc)
            {
                w.WriteStartElement("Placemark");
                var names = f.Attributes.GetNames();
                var title = new[] { "so_nha", "ten", "name", "ma_ho_so" }.FirstOrDefault(n => names.Contains(n) && f.Attributes[n] is string s && s.Length > 0);
                if (title is not null) w.WriteElementString("name", f.Attributes[title]?.ToString());
                w.WriteStartElement("ExtendedData");
                foreach (var n in names)
                {
                    w.WriteStartElement("Data");
                    w.WriteAttributeString("name", n);
                    w.WriteElementString("value", Convert.ToString(f.Attributes[n], CultureInfo.InvariantCulture));
                    w.WriteEndElement();
                }
                w.WriteEndElement();
                WriteGeometry(w, f.Geometry);
                w.WriteEndElement();
            }
            w.WriteEndElement();
            w.WriteEndElement();
        }
        return new UTF8Encoding(false).GetBytes(sb.ToString().Replace("encoding=\"utf-16\"", "encoding=\"utf-8\""));
    }

    private static string Coords(IEnumerable<Coordinate> cs) => string.Join(' ', cs.Select(c => string.Create(CultureInfo.InvariantCulture, $"{c.X:0.#######},{c.Y:0.#######}")));

    private static void WriteGeometry(XmlWriter w, Geometry g)
    {
        switch (g)
        {
            case Point p:
                w.WriteStartElement("Point"); w.WriteElementString("coordinates", Coords([p.Coordinate])); w.WriteEndElement();
                break;
            case LineString l:
                w.WriteStartElement("LineString"); w.WriteElementString("coordinates", Coords(l.Coordinates)); w.WriteEndElement();
                break;
            case Polygon poly:
                w.WriteStartElement("Polygon");
                w.WriteStartElement("outerBoundaryIs"); w.WriteStartElement("LinearRing"); w.WriteElementString("coordinates", Coords(poly.ExteriorRing.Coordinates)); w.WriteEndElement(); w.WriteEndElement();
                foreach (var hole in poly.InteriorRings)
                {
                    w.WriteStartElement("innerBoundaryIs"); w.WriteStartElement("LinearRing"); w.WriteElementString("coordinates", Coords(hole.Coordinates)); w.WriteEndElement(); w.WriteEndElement();
                }
                w.WriteEndElement();
                break;
            case GeometryCollection multi:
                w.WriteStartElement("MultiGeometry");
                foreach (var part in multi.Geometries) WriteGeometry(w, part);
                w.WriteEndElement();
                break;
        }
    }
}
