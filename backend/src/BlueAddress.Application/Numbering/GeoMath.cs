using BlueAddress.Domain;
using NetTopologySuite.Geometries;
using NetTopologySuite.LinearReferencing;

namespace BlueAddress.Application.Numbering;

/// <summary>Result of locating a point along a street line (HS-05).</summary>
public record LinePosition(double ChainageM, Side Side, double DistanceM, double LengthM);

/// <summary>
/// Linear referencing on WGS84 coordinates using a local equirectangular projection (accurate to &lt;0.1% at ward scale).
/// Equivalent to ST_LineLocatePoint × ST_Length(geography) and side from the signed cross product.
/// </summary>
public static class GeoMath
{
    private const double R = 6371008.8;
    public static readonly GeometryFactory Factory = new(new PrecisionModel(), 4326);

    public static Point Pt(double lng, double lat) => Factory.CreatePoint(new Coordinate(lng, lat));

    private static (double x, double y) Proj(Coordinate c, double lat0, double lng0)
    {
        var x = (c.X - lng0) * Math.PI / 180 * R * Math.Cos(lat0 * Math.PI / 180);
        var y = (c.Y - lat0) * Math.PI / 180 * R;
        return (x, y);
    }

    private static LineString ProjectLine(LineString line, double lat0, double lng0)
    {
        var gf = new GeometryFactory();
        return gf.CreateLineString(line.Coordinates.Select(c => { var (x, y) = Proj(c, lat0, lng0); return new Coordinate(x, y); }).ToArray());
    }

    public static double LengthM(LineString line)
    {
        if (line.NumPoints < 2) return 0;
        var c0 = line.Coordinates[0];
        return ProjectLine(line, c0.Y, c0.X).Length;
    }

    public static double DistanceM(double lng1, double lat1, double lng2, double lat2)
    {
        var dLat = (lat2 - lat1) * Math.PI / 180;
        var dLng = (lng2 - lng1) * Math.PI / 180;
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(lat1 * Math.PI / 180) * Math.Cos(lat2 * Math.PI / 180) * Math.Sin(dLng / 2) * Math.Sin(dLng / 2);
        return 2 * R * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    /// <summary>Chainage (m from start), side (left/right relative to direction) and perpendicular distance.</summary>
    public static LinePosition Locate(LineString line, Point p)
    {
        var lat0 = p.Y; var lng0 = p.X;
        var pl = ProjectLine(line, lat0, lng0);
        var pt = new Coordinate(0, 0);
        var lil = new LengthIndexedLine(pl);
        var idx = lil.Project(pt);
        var proj = lil.ExtractPoint(idx);
        var dist = Math.Sqrt(proj.X * proj.X + proj.Y * proj.Y);

        // Direction of the segment at the projected location.
        var a = lil.ExtractPoint(Math.Max(0, idx - 0.5));
        var b = lil.ExtractPoint(Math.Min(pl.Length, idx + 0.5));
        if (a.Equals2D(b)) { a = pl.Coordinates[0]; b = pl.Coordinates[^1]; }
        var cross = (b.X - a.X) * (pt.Y - a.Y) - (b.Y - a.Y) * (pt.X - a.X);
        var side = cross >= 0 ? Side.Left : Side.Right;
        return new LinePosition(Math.Round(idx, 2), side, Math.Round(dist, 2), Math.Round(pl.Length, 2));
    }

    /// <summary>Point at the given chainage, offset to a side by offsetM (used by seed generators).</summary>
    public static Point PointAt(LineString line, double chainageM, Side side, double offsetM)
    {
        var c0 = line.Coordinates[0];
        var lat0 = c0.Y; var lng0 = c0.X;
        var pl = ProjectLine(line, lat0, lng0);
        var lil = new LengthIndexedLine(pl);
        var at = lil.ExtractPoint(chainageM);
        var a = lil.ExtractPoint(Math.Max(0, chainageM - 0.5));
        var b = lil.ExtractPoint(Math.Min(pl.Length, chainageM + 0.5));
        var dx = b.X - a.X; var dy = b.Y - a.Y; var len = Math.Sqrt(dx * dx + dy * dy);
        if (len == 0) { dx = 1; dy = 0; len = 1; }
        // Left normal = (-dy, dx)
        var nx = -dy / len; var ny = dx / len;
        if (side == Side.Right) { nx = -nx; ny = -ny; }
        var x = at.X + nx * offsetM; var y = at.Y + ny * offsetM;
        var lat = lat0 + y / R * 180 / Math.PI;
        var lng = lng0 + x / (R * Math.Cos(lat0 * Math.PI / 180)) * 180 / Math.PI;
        return Pt(lng, lat);
    }

    public static LineString Reverse(LineString line) => (LineString)line.Reverse();
}
