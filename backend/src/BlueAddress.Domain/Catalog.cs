using NetTopologySuite.Geometries;

namespace BlueAddress.Domain;

// SPEC §4.2 — catalogs

/// <summary>DM-02/DM-03: street / alley. Geometry drawn in numbering direction (start → end).</summary>
public class Street : AuditableEntity
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public StreetType Type { get; set; }
    public Guid? ParentStreetId { get; set; }
    public Street? ParentStreet { get; set; }
    public Guid AdminUnitId { get; set; }
    public AdminUnit? AdminUnit { get; set; }
    public string? StartPointName { get; set; }
    public string? EndPointName { get; set; }
    public LineString? Geometry { get; set; }
    /// <summary>Computed by ST_Length(geography).</summary>
    public double? LengthM { get; set; }
    public string? NumberingDirection { get; set; }
    /// <summary>Side holding odd numbers, relative to numbering direction. Default Left (TT 08/2024).</summary>
    public Side OddSide { get; set; } = Side.Left;
    public NumberingMethod NumberingMethod { get; set; } = NumberingMethod.Sequential;
    /// <summary>Metres per number unit when NumberingMethod = Distance.</summary>
    public double DistanceUnitM { get; set; } = 2;
    public double? WidthM { get; set; }
    public List<string> Aliases { get; set; } = [];
    public string Status { get; set; } = "Active";
    public string? OsmId { get; set; }
    public List<StreetHamlet> Hamlets { get; set; } = [];
}

public class StreetHamlet
{
    public Guid StreetId { get; set; }
    public Guid HamletId { get; set; }
}

public class StreetSign : AuditableEntity
{
    public Guid StreetId { get; set; }
    public Point? Location { get; set; }
    public StreetSignStatus Status { get; set; }
    public List<Guid> PhotoIds { get; set; } = [];
    public DateTime? InstalledAt { get; set; }
    public string? Notes { get; set; }
}

/// <summary>DM-04 building types and usage statuses share this shape.</summary>
public abstract class SimpleCatalog : AuditableEntity
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}
public class BuildingType : SimpleCatalog;
public class UsageStatus : SimpleCatalog;

/// <summary>DM-05: record status with display colour used consistently in tables and maps.</summary>
public class RecordStatus : AuditableEntity
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string ColorHex { get; set; } = "#1677ff";
    public StatusGroup Group { get; set; }
    public bool IsFinal { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>QT-08/QT-09: key → JSON value.</summary>
public class SystemSetting
{
    public string Key { get; set; } = "";
    public string ValueJson { get; set; } = "null";
    public DateTime UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
}
