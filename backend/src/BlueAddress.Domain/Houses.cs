using NetTopologySuite.Geometries;

namespace BlueAddress.Domain;

// SPEC §4.3 — house record (central entity)

public class House : AuditableEntity
{
    // Identity
    /// <summary>Immutable identifier {CommuneCode}-{000001}.</summary>
    public string HouseCode { get; set; } = "";
    /// <summary>16-char random token for public URL /q/{QrToken}.</summary>
    public string QrToken { get; set; } = "";

    // Area
    public Guid CommuneId { get; set; }
    public Guid? HamletId { get; set; }
    public AdminUnit? Hamlet { get; set; }
    public Guid? StreetId { get; set; }
    public Street? Street { get; set; }
    public Guid? ParentStreetId { get; set; }

    // Number
    public string? CurrentNumber { get; set; }
    public int? MainNumber { get; set; }
    public string? SubSuffix { get; set; }
    public NumberType NumberType { get; set; } = NumberType.Main;
    public PositionType PositionType { get; set; } = PositionType.Frontage;
    /// <summary>Lẻ / Chẵn side of the street declared for this record.</summary>
    public Parity? Side { get; set; }
    public NumberStatus NumberStatus { get; set; } = NumberStatus.NoNumber;

    // Address
    public string? OldAddress { get; set; }
    public string? NewAddress { get; set; }
    public string? StandardizedAddressJson { get; set; }
    /// <summary>Raw street name as imported when it did not match the catalog (DM-03 reconciliation).</summary>
    public string? RawStreetName { get; set; }

    // Owner (PII encrypted at application level)
    public string? OwnerName { get; set; }
    public string? OwnerNameUnaccent { get; set; }
    public string? OwnerIdNumberEnc { get; set; }
    public string? OwnerIdNumberHash { get; set; }
    public string? OwnerPhoneEnc { get; set; }
    public string? OwnerPhoneHash { get; set; }
    public string? RepresentativeName { get; set; }
    public int? HouseholdCount { get; set; }

    // Building
    public Guid? BuildingTypeId { get; set; }
    public int? Floors { get; set; }
    public double? LandAreaM2 { get; set; }
    public double? FloorAreaM2 { get; set; }
    public Guid? UsageStatusId { get; set; }
    public bool NeedsPlate { get; set; }
    public string? Notes { get; set; }

    // Spatial (HS-05)
    public Point? Location { get; set; }
    public double? LocationAccuracyM { get; set; }
    public LocationSource? LocationSource { get; set; }
    public double? ChainageM { get; set; }
    public Side? ComputedSide { get; set; }
    public double? DistanceToStreetM { get; set; }

    // Workflow
    public ReviewStage ReviewStage { get; set; } = ReviewStage.Proposed;
    /// <summary>Set when the record is sent for checking (tình huống 4) — "chờ kiểm tra".</summary>
    public DateTime? SubmittedAt { get; set; }
    public Guid? SubmittedBy { get; set; }
    /// <summary>Offline-suggested number that must be confirmed again (DD-05).</summary>
    public bool NumberNeedsReconfirm { get; set; }
    public Guid? StatusId { get; set; }
    public RecordStatus? Status { get; set; }
    public bool NeedsResurvey { get; set; }
    public string? ResurveyReason { get; set; }
    public Guid? ResurveyMarkedBy { get; set; }
    public DateTime? ResurveyMarkedAt { get; set; }
    /// <summary>Flag set when saved despite duplicate number warning (draft with flag).</summary>
    public bool HasRuleWarning { get; set; }

    // Origin (DM-06)
    public RecordSource Source { get; set; } = RecordSource.Created;
    public Guid? ImportBatchId { get; set; }

    // HS-03
    public DateTime NumberEditableUntil { get; set; }

    /// <summary>Denormalized current plate status for filters.</summary>
    public PlateStatus? PlateStatus { get; set; }

    public List<HousePhoto> Photos { get; set; } = [];
}

public class HouseAddressHistory : Entity
{
    public Guid HouseId { get; set; }
    public string? OldNumber { get; set; }
    public string? NewNumber { get; set; }
    public string? OldAddress { get; set; }
    public string? NewAddress { get; set; }
    public AddressChangeType ChangeType { get; set; }
    public string? Reason { get; set; }
    public string? DecisionNo { get; set; }
    public DateOnly? EffectiveDate { get; set; }
    public Guid? ChangedBy { get; set; }
    public string? ChangedByName { get; set; }
    public DateTime ChangedAt { get; set; }
}

/// <summary>HS-06: per-field diff.</summary>
public class HouseChangeLog : Entity
{
    public Guid HouseId { get; set; }
    public string Field { get; set; } = "";
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public Guid? ChangedBy { get; set; }
    public string? ChangedByName { get; set; }
    public DateTime ChangedAt { get; set; }
}

/// <summary>HS-04</summary>
public class HousePhoto : Entity
{
    public Guid HouseId { get; set; }
    public PhotoType PhotoType { get; set; }
    public string ObjectKey { get; set; } = "";
    public string? ThumbnailKey { get; set; }
    public DateTime? TakenAt { get; set; }
    public Point? Location { get; set; }
    public Guid? UploadedBy { get; set; }
    public DateTime UploadedAt { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool IsDeleted { get; set; }
}

/// <summary>HS-07: review stage transitions (history of processing).</summary>
public class HouseReviewEvent : Entity
{
    public Guid HouseId { get; set; }
    public ReviewStage FromStage { get; set; }
    public ReviewStage ToStage { get; set; }
    public string Action { get; set; } = "";
    public Guid? ByUserId { get; set; }
    public string? ByUserName { get; set; }
    public DateTime At { get; set; }
    public string? Reason { get; set; }
}

/// <summary>HS-05: location history.</summary>
public class HouseLocationHistory : Entity
{
    public Guid HouseId { get; set; }
    public Point? OldLocation { get; set; }
    public Point? NewLocation { get; set; }
    public Guid? ChangedBy { get; set; }
    public DateTime ChangedAt { get; set; }
}

/// <summary>§9: rule check warnings (duplicate number, parity, order, sub without main, far from street).</summary>
public class RuleWarning : Entity
{
    public WarningType Type { get; set; }
    public Guid HouseId { get; set; }
    public Guid? RelatedHouseId { get; set; }
    public Guid? StreetId { get; set; }
    public Guid CommuneId { get; set; }
    public string Message { get; set; } = "";
    public WarningStatus Status { get; set; } = WarningStatus.New;
    public string? HandleNote { get; set; }
    public Guid? HandledBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? HandledAt { get; set; }
    /// <summary>Stable fingerprint to avoid re-creating the same warning.</summary>
    public string Fingerprint { get; set; } = "";
}
