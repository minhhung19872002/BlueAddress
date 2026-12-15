using NetTopologySuite.Geometries;

namespace BlueAddress.Domain;

// SPEC §4.4 numbering plans (PA)
public class NumberingPlan : AuditableEntity
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public Guid StreetId { get; set; }
    public Street? Street { get; set; }
    public Guid CommuneId { get; set; }
    public PlanScope Scope { get; set; } = PlanScope.Whole;
    public double? FromChainageM { get; set; }
    public double? ToChainageM { get; set; }
    public bool SplitOddEven { get; set; } = true;
    public Side OddSide { get; set; } = Side.Left;
    public int StartNumber { get; set; } = 1;
    public int Step { get; set; } = 2;
    public NumberingMethod Method { get; set; } = NumberingMethod.Sequential;
    public double DistanceUnitM { get; set; } = 2;
    public PlanStatus Status { get; set; } = PlanStatus.Draft;
    public Guid? SubmittedBy { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public Guid? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public string? RejectReason { get; set; }
    public List<NumberingPlanItem> Items { get; set; } = [];
}

public class NumberingPlanItem : Entity
{
    public Guid PlanId { get; set; }
    public Guid HouseId { get; set; }
    public House? House { get; set; }
    public Side? Side { get; set; }
    public int OrderIndex { get; set; }
    public string? OldNumber { get; set; }
    public string? ProposedNumber { get; set; }
    public string? ValidationErrorsJson { get; set; }
    public bool IsManualOverride { get; set; }
}

// SPEC §4.5 plates (BS)
public class HousePlate : AuditableEntity
{
    public Guid HouseId { get; set; }
    public House? House { get; set; }
    public string PlateNumber { get; set; } = "";
    public PlateIssueType IssueType { get; set; }
    public PlateStatus Status { get; set; } = PlateStatus.Issued;
    public DateTime IssuedAt { get; set; }
    public DateTime? InstalledAt { get; set; }
    public Guid? InstalledBy { get; set; }
    public string? NotInstalledReason { get; set; }
    public DateTime? RevokedAt { get; set; }
    public string? RevokeReason { get; set; }
    public List<Guid> PhotoIds { get; set; } = [];
    public Point? Location { get; set; }
    public Guid? InstallTaskId { get; set; }
}

public class HousePlateEvent : Entity
{
    public Guid PlateId { get; set; }
    public PlateStatus? FromStatus { get; set; }
    public PlateStatus ToStatus { get; set; }
    public string? Note { get; set; }
    public Guid? ByUserId { get; set; }
    public string? ByUserName { get; set; }
    public DateTime At { get; set; }
}

// SPEC §4.6 survey / install campaigns
public class Campaign : AuditableEntity
{
    public CampaignType Type { get; set; }
    public string Name { get; set; } = "";
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public Guid CommuneId { get; set; }
    public CampaignStatus Status { get; set; } = CampaignStatus.Running;
    public int PlannedHouseCount { get; set; }
}

public class Zone : AuditableEntity
{
    public Guid CampaignId { get; set; }
    public string Name { get; set; } = "";
    public Polygon? Geometry { get; set; }
    public string Color { get; set; } = "#1677ff";
    public List<ZoneStreet> Streets { get; set; } = [];
}

public class ZoneStreet
{
    public Guid ZoneId { get; set; }
    public Guid StreetId { get; set; }
}

public class FieldTask : AuditableEntity
{
    public Guid CampaignId { get; set; }
    public Campaign? Campaign { get; set; }
    public Guid? ZoneId { get; set; }
    public Zone? Zone { get; set; }
    public Guid AssigneeUserId { get; set; }
    public User? Assignee { get; set; }
    public int QuotaHouses { get; set; }
    public DateOnly? DueDate { get; set; }
    public string? Notes { get; set; }
    public FieldTaskStatus Status { get; set; } = FieldTaskStatus.Assigned;
    public DateTime? StartedAt { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
}

public class FieldTaskEvent : Entity
{
    public Guid TaskId { get; set; }
    public string EventType { get; set; } = "";
    public string Message { get; set; } = "";
    public Guid? ByUserId { get; set; }
    public string? ByUserName { get; set; }
    public DateTime At { get; set; }
}

public class FieldTaskHouse
{
    public Guid TaskId { get; set; }
    public Guid HouseId { get; set; }
    public House? House { get; set; }
    public TaskHouseResult Result { get; set; } = TaskHouseResult.Pending;
    public string? ReviewNote { get; set; }
    public DateTime AddedAt { get; set; }
    public DateTime? ReviewedAt { get; set; }
}

public class DailyPlan : Entity
{
    public Guid CampaignId { get; set; }
    public DateOnly Date { get; set; }
    public Guid? UserId { get; set; }
    public Guid? HamletId { get; set; }
    public int PlannedCount { get; set; }
}

// SPEC §4.7 administrative dossiers (HC)
public class AdminDossier : AuditableEntity
{
    public string DossierNo { get; set; } = "";
    public DossierRequestType RequestType { get; set; }
    public DossierChannel Channel { get; set; }
    public Guid CommuneId { get; set; }
    public string ApplicantName { get; set; } = "";
    public string? ApplicantIdNumberEnc { get; set; }
    public string? ApplicantPhoneEnc { get; set; }
    public string? ApplicantAddress { get; set; }
    public string? Content { get; set; }
    public Guid? HouseId { get; set; }
    public House? House { get; set; }
    public DossierStep CurrentStep { get; set; } = DossierStep.Receive;
    public DossierStatus Status { get; set; } = DossierStatus.Processing;
    public DateTime ReceivedAt { get; set; }
    public DateTime DueDate { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string? Result { get; set; }
    public string? RejectReason { get; set; }
    public string TrackingCode { get; set; } = "";
    public string? CertificatePdfKey { get; set; }
    public string? SignedPdfKey { get; set; }
    public Guid? CurrentAssigneeId { get; set; }
    /// <summary>Survey task created from the "Khảo sát" step (HC-02 → mobile).</summary>
    public Guid? SurveyTaskId { get; set; }
    public string? CertificateNo { get; set; }
    public DateTime? SignedAt { get; set; }
    public string? SignedBy { get; set; }
    public string? SignatureProvider { get; set; }
    public List<DossierStepRecord> Steps { get; set; } = [];
}

public class DossierStepRecord : Entity
{
    public Guid DossierId { get; set; }
    public DossierStep Step { get; set; }
    public Guid? AssigneeUserId { get; set; }
    public string? AssigneeName { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime DueAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string? Note { get; set; }
    public bool IsOverdue { get; set; }
}

public class DossierAttachment : Entity
{
    public Guid DossierId { get; set; }
    public Guid? StepId { get; set; }
    public string FileName { get; set; } = "";
    public string ObjectKey { get; set; } = "";
    public string DocType { get; set; } = "Khác";
    public Guid? UploadedBy { get; set; }
    public DateTime UploadedAt { get; set; }
    public long Size { get; set; }
}

public class DossierNote : Entity
{
    public Guid DossierId { get; set; }
    public string Content { get; set; } = "";
    public Guid? ByUserId { get; set; }
    public string? ByUserName { get; set; }
    public DateTime At { get; set; }
}

public class CitizenFeedback : AuditableEntity
{
    public Guid? HouseId { get; set; }
    public Guid? CommuneId { get; set; }
    public string? QrToken { get; set; }
    public FeedbackType Type { get; set; }
    public string Content { get; set; } = "";
    public string? ContactPhoneEnc { get; set; }
    public string? ContactEmail { get; set; }
    public string? PhotoKey { get; set; }
    public FeedbackStatus Status { get; set; } = FeedbackStatus.New;
    public Guid? HandledBy { get; set; }
    public string? Response { get; set; }
    public DateTime? RespondedAt { get; set; }
    public string TrackingCode { get; set; } = "";
    public string? AddressText { get; set; }
    public Point? Location { get; set; }
}
