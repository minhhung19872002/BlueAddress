using BlueAddress.Application.Numbering;
using BlueAddress.Domain;
using NetTopologySuite.Geometries;

namespace BlueAddress.Application.Features.Geo;

/// <summary>HS-05: recompute ChainageM / ComputedSide / distance to street when location or street changes.</summary>
public static class HouseGeo
{
    public static void Recompute(House h, Street? street)
    {
        if (h.Location is null || street?.Geometry is null || street.Geometry.NumPoints < 2)
        {
            h.ChainageM = null; h.ComputedSide = null; h.DistanceToStreetM = null;
            return;
        }
        var pos = GeoMath.Locate(street.Geometry, h.Location);
        h.ChainageM = pos.ChainageM;
        h.ComputedSide = pos.Side;
        h.DistanceToStreetM = pos.DistanceM;
    }

    /// <summary>Parity suggested by location relative to the street's odd side (HS-02 "tự gợi ý").</summary>
    public static Parity? SuggestedParity(House h, Street? street)
        => h.ComputedSide is { } s && street is not null ? ParityRules.ParityOf(s, street.OddSide) : null;

    public static Point? ToPoint(double? lng, double? lat)
        => lng is null || lat is null ? null : GeoMath.Pt(lng.Value, lat.Value);

    public static double StreetLength(LineString? line) => line is null ? 0 : Math.Round(GeoMath.LengthM(line), 1);
}
