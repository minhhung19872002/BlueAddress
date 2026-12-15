using BlueAddress.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace BlueAddress.Application.Common;

/// <summary>Authenticated caller and its data scope (QT-06).</summary>
public interface ICurrentUser
{
    Guid? UserId { get; }
    string? Username { get; }
    string? FullName { get; }
    bool IsAuthenticated { get; }
    AccountLevel? Level { get; }
    /// <summary>Commune of the user (for Commune or Hamlet accounts).</summary>
    Guid? CommuneId { get; }
    /// <summary>Hamlet of the user (Hamlet accounts only).</summary>
    Guid? HamletId { get; }
    IReadOnlySet<string> Permissions { get; }
    string? Ip { get; }
    string? UserAgent { get; }
    bool Has(string permission);
    /// <summary>True when the data scope cannot be determined → deny by default.</summary>
    bool ScopeUnresolved { get; }
}

public interface IAppDbContext
{
    DbSet<AdminUnit> AdminUnits { get; }
    DbSet<Department> Departments { get; }
    DbSet<User> Users { get; }
    DbSet<Role> Roles { get; }
    DbSet<Permission> Permissions { get; }
    DbSet<RolePermission> RolePermissions { get; }
    DbSet<UserRole> UserRoles { get; }
    DbSet<RefreshToken> RefreshTokens { get; }
    DbSet<Street> Streets { get; }
    DbSet<StreetHamlet> StreetHamlets { get; }
    DbSet<StreetSign> StreetSigns { get; }
    DbSet<BuildingType> BuildingTypes { get; }
    DbSet<UsageStatus> UsageStatuses { get; }
    DbSet<RecordStatus> RecordStatuses { get; }
    DbSet<SystemSetting> SystemSettings { get; }
    DbSet<House> Houses { get; }
    DbSet<HouseAddressHistory> HouseAddressHistory { get; }
    DbSet<HouseChangeLog> HouseChangeLogs { get; }
    DbSet<HousePhoto> HousePhotos { get; }
    DbSet<HouseReviewEvent> HouseReviewEvents { get; }
    DbSet<HouseLocationHistory> HouseLocationHistory { get; }
    DbSet<RuleWarning> RuleWarnings { get; }
    DbSet<NumberingPlan> NumberingPlans { get; }
    DbSet<NumberingPlanItem> NumberingPlanItems { get; }
    DbSet<HousePlate> HousePlates { get; }
    DbSet<HousePlateEvent> HousePlateEvents { get; }
    DbSet<Campaign> Campaigns { get; }
    DbSet<Zone> Zones { get; }
    DbSet<ZoneStreet> ZoneStreets { get; }
    DbSet<FieldTask> FieldTasks { get; }
    DbSet<FieldTaskEvent> FieldTaskEvents { get; }
    DbSet<FieldTaskHouse> FieldTaskHouses { get; }
    DbSet<DailyPlan> DailyPlans { get; }
    DbSet<AdminDossier> AdminDossiers { get; }
    DbSet<DossierStepRecord> DossierSteps { get; }
    DbSet<DossierAttachment> DossierAttachments { get; }
    DbSet<DossierNote> DossierNotes { get; }
    DbSet<CitizenFeedback> CitizenFeedback { get; }
    DbSet<AuditLog> AuditLogs { get; }
    DbSet<Notification> Notifications { get; }
    DbSet<Reminder> Reminders { get; }
    DbSet<ImportBatch> ImportBatches { get; }
    DbSet<ImportMappingTemplate> ImportMappingTemplates { get; }
    DbSet<BackupJob> BackupJobs { get; }
    DbSet<ClientTelemetry> ClientTelemetry { get; }
    DbSet<ApiClient> ApiClients { get; }
    DbSet<IdempotencyRecord> IdempotencyRecords { get; }
    DbSet<Counter> Counters { get; }
    DatabaseFacade Database { get; }
    Task<int> SaveChangesAsync(CancellationToken ct = default);
    /// <summary>Atomically increments a named counter (SELECT … FOR UPDATE semantics via UPSERT).</summary>
    Task<long> NextCounterAsync(string key, CancellationToken ct = default);
    /// <summary>Bypass QT-06 scope (public portal, integration API, jobs) — caller must restrict data itself.</summary>
    void EnterSystemScope();
}

/// <summary>PII protection: AES-256-GCM encryption + HMAC-SHA256 hash for exact search (NĐ 13/2023).</summary>
public interface IPiiProtector
{
    string? Encrypt(string? plain);
    string? Decrypt(string? cipher);
    string? Hash(string? plain);
}

public interface IFileStorage
{
    Task PutAsync(string key, Stream data, string contentType, CancellationToken ct = default);
    Task<Stream> GetAsync(string key, CancellationToken ct = default);
    Task DeleteAsync(string key, CancellationToken ct = default);
    Task<bool> HealthAsync(CancellationToken ct = default);
    /// <summary>All object keys under a prefix (backup mirror).</summary>
    IAsyncEnumerable<string> ListAsync(string prefix = "", CancellationToken ct = default);
}

/// <summary>TB-01: persists notifications and pushes realtime (SignalR).</summary>
public interface INotifier
{
    Task NotifyAsync(IEnumerable<Guid> userIds, string title, string? body, string? link, string type = "info", CancellationToken ct = default);
    /// <summary>Broadcast a data-changed event (dashboard refresh).</summary>
    Task BroadcastAsync(string topic, object? payload = null);
}

/// <summary>External notification channel (SMS / Zalo / email). Demo implementation logs.</summary>
public interface INotificationChannel
{
    Task SendAsync(string to, string subject, string body, CancellationToken ct = default);
}

public record RouteStep(string Instruction, double DistanceM, double DurationS, double[] Location);
public record RouteResult(double DistanceM, double DurationS, double[][] Coordinates, List<RouteStep> Steps, string Provider);

/// <summary>Routing abstraction (OSRM default; VietMap / Google pluggable).</summary>
public interface IRoutingProvider
{
    Task<RouteResult?> RouteAsync(double fromLng, double fromLat, double toLng, double toLat, string profile, CancellationToken ct = default);
    Task<bool> HealthAsync(CancellationToken ct = default);
}

public record SignResult(byte[] SignedPdf, string SignerName, DateTime SignedAt, string Provider);
public record SignatureVerification(bool HasSignature, bool IsValid, string? Signer, DateTime? SignedAt, string Message);

/// <summary>HC: digital signature for certificates (upload signed, remote signing, demo self-signed).</summary>
public interface IDigitalSignatureProvider
{
    string Name { get; }
    Task<SignResult> SignAsync(byte[] pdf, string signerName, string reason, CancellationToken ct = default);
}
