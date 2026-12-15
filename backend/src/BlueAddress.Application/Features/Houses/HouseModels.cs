using BlueAddress.Domain;

namespace BlueAddress.Application.Features.Houses;

/// <summary>HS-02 input. Lng/Lat in WGS84. Version = xmin read by the client (optimistic concurrency).</summary>
public class HouseInput
{
    public Guid? Id { get; set; }                // client-generated UUID (mobile offline)
    public Guid? HamletId { get; set; }
    public Guid? StreetId { get; set; }
    public string? RawStreetName { get; set; }
    public Guid? ParentStreetId { get; set; }
    public string? CurrentNumber { get; set; }
    public NumberType? NumberType { get; set; }
    public PositionType? PositionType { get; set; }
    public Parity? Side { get; set; }
    public NumberStatus? NumberStatus { get; set; }
    public string? OldAddress { get; set; }
    public string? NewAddress { get; set; }
    public string? OwnerName { get; set; }
    public string? OwnerIdNumber { get; set; }
    public string? OwnerPhone { get; set; }
    public string? RepresentativeName { get; set; }
    public int? HouseholdCount { get; set; }
    public Guid? BuildingTypeId { get; set; }
    public int? Floors { get; set; }
    public double? LandAreaM2 { get; set; }
    public double? FloorAreaM2 { get; set; }
    public Guid? UsageStatusId { get; set; }
    public bool? NeedsPlate { get; set; }
    public string? Notes { get; set; }
    public double? Lng { get; set; }
    public double? Lat { get; set; }
    public double? LocationAccuracyM { get; set; }
    public LocationSource? LocationSource { get; set; }
    public RecordSource? Source { get; set; }
    public uint? Version { get; set; }
    /// <summary>Required when editing the number after the lock period (HS-03) or when changing address.</summary>
    public string? Reason { get; set; }
    public AddressChangeType? ChangeType { get; set; }
    public string? DecisionNo { get; set; }
    /// <summary>Link the created house to a field task (survey from mobile).</summary>
    public Guid? TaskId { get; set; }
    /// <summary>Confirmed suggestion (§9 step 7) — recorded as "Gợi ý tự động" in history.</summary>
    public bool FromSuggestion { get; set; }
    public bool NeedsReconfirm { get; set; }
}

public record HouseWarning(string Code, string Message, string Severity, Guid? RelatedHouseId = null);

public record SaveResult(Guid Id, string HouseCode, uint Version, List<HouseWarning> Warnings);

/// <summary>HS-01 filters shared by list, export, map and GeoJSON export (BD-04).</summary>
public class HouseFilter
{
    public string? Q { get; set; }
    public Guid? HamletId { get; set; }
    public List<Guid>? HamletIds { get; set; }
    public Guid? StreetId { get; set; }
    public NumberStatus? NumberStatus { get; set; }
    public NumberType? NumberType { get; set; }
    public PositionType? PositionType { get; set; }
    public ReviewStage? ReviewStage { get; set; }
    public RecordSource? Source { get; set; }
    public PlateStatus? PlateStatus { get; set; }
    /// <summary>"none" = chưa gắn biển (no plate or not installed).</summary>
    public string? Plate { get; set; }
    public bool? NeedsResurvey { get; set; }
    public bool? HasWarning { get; set; }
    public DateTime? CreatedFrom { get; set; }
    public DateTime? CreatedTo { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? ImportBatchId { get; set; }
    public string? Kpi { get; set; }
    public double? MinLng { get; set; }
    public double? MinLat { get; set; }
    public double? MaxLng { get; set; }
    public double? MaxLat { get; set; }
    public List<Guid>? Ids { get; set; }
}

public static class AddressFormatter
{
    /// <summary>"{Số nhà} {Tên đường}, {Khu phố}, {Phường}, {Tỉnh}" (SPEC §4.3).</summary>
    public static string Format(string? number, string? street, string? hamlet, string? commune, string? province)
    {
        var first = string.Join(" ", new[] { number, street }.Where(s => !string.IsNullOrWhiteSpace(s)));
        return string.Join(", ", new[] { first, hamlet, commune, province }.Where(s => !string.IsNullOrWhiteSpace(s)));
    }
}
