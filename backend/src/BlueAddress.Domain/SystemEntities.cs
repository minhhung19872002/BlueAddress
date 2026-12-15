namespace BlueAddress.Domain;

// SPEC §4.8 — system tables

/// <summary>QT-07: automatic audit log written by SaveChangesInterceptor.</summary>
public class AuditLog : Entity
{
    public DateTime At { get; set; }
    public Guid? UserId { get; set; }
    public string? Username { get; set; }
    public string? Ip { get; set; }
    public string? UserAgent { get; set; }
    public string EntityType { get; set; } = "";
    public string? EntityId { get; set; }
    /// <summary>Create / Update / Delete / Approve / Login / ViewPii / Security …</summary>
    public string Action { get; set; } = "";
    public string? BeforeJson { get; set; }
    public string? AfterJson { get; set; }
    public string? Summary { get; set; }
}

/// <summary>TB-01</summary>
public class Notification : Entity
{
    public Guid UserId { get; set; }
    public string Title { get; set; } = "";
    public string? Body { get; set; }
    public string? Link { get; set; }
    public bool IsRead { get; set; }
    public DateTime CreatedAt { get; set; }
    public string Type { get; set; } = "info";
}

/// <summary>TB-02 manual reminders.</summary>
public class Reminder : Entity
{
    public Guid UserId { get; set; }
    public Guid? CreatedBy { get; set; }
    public string Content { get; set; } = "";
    public DateTime DueAt { get; set; }
    public bool IsDone { get; set; }
    public bool Notified { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>DM-06 import batches.</summary>
public class ImportBatch : Entity
{
    public string Kind { get; set; } = "houses";
    public string FileName { get; set; } = "";
    public Guid? ImportedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public int TotalRows { get; set; }
    public int ImportedRows { get; set; }
    public int ErrorRows { get; set; }
    public string? ErrorFileKey { get; set; }
    /// <summary>Uploaded → Validated → Imported → Undone.</summary>
    public string Status { get; set; } = "Uploaded";
    public DateTime? UndoneAt { get; set; }
    public Guid? UndoneBy { get; set; }
    public string? UndoReason { get; set; }
    public string? ImportedByName { get; set; }
    public string? SheetName { get; set; }
    /// <summary>Parsed rows staged in object storage (JSON) so validation can be re-run with another mapping.</summary>
    public string? RowsKey { get; set; }
    public string? ColumnsJson { get; set; }
    public string? MappingJson { get; set; }
    public string? OptionsJson { get; set; }
    public int WarningRows { get; set; }
    public int SkippedRows { get; set; }
    public DateTime? ImportedAt { get; set; }
}

/// <summary>DM-06 saved column mapping templates.</summary>
public class ImportMappingTemplate : Entity
{
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "houses";
    public string MappingJson { get; set; } = "{}";
    public DateTime CreatedAt { get; set; }
}

public class BackupJob : Entity
{
    public DateTime StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public long SizeBytes { get; set; }
    public string Status { get; set; } = "Running";
    public string? Path { get; set; }
    public string Kind { get; set; } = "Daily";
    public string? Message { get; set; }
    public DateTime? LastRestoreTestAt { get; set; }
    public string? LastRestoreTestResult { get; set; }
}

/// <summary>QT-10 client telemetry (JS errors, map load time).</summary>
public class ClientTelemetry : Entity
{
    public DateTime At { get; set; }
    public string Kind { get; set; } = "error";
    public string? Message { get; set; }
    public double? ValueMs { get; set; }
    public string? Url { get; set; }
    public string? UserAgent { get; set; }
    public Guid? UserId { get; set; }
}

/// <summary>§18: API clients for LGSP integration.</summary>
public class ApiClient : AuditableEntity
{
    public string ClientId { get; set; } = "";
    public string Name { get; set; } = "";
    public string SecretHash { get; set; } = "";
    public List<string> Scopes { get; set; } = [];
    public bool IsActive { get; set; } = true;
    public DateTime? LastUsedAt { get; set; }
}

/// <summary>§18: call log of the integration API (who, what, result, duration).</summary>
public class ApiCallLog : Entity
{
    public DateTime At { get; set; }
    public Guid? ApiClientId { get; set; }
    public string? ClientId { get; set; }
    public string Method { get; set; } = "";
    public string Path { get; set; } = "";
    public int Status { get; set; }
    public int DurationMs { get; set; }
    public string? Ip { get; set; }
}

/// <summary>DD-06 idempotency keys for offline sync.</summary>
public class IdempotencyRecord
{
    public string Key { get; set; } = "";
    public string Operation { get; set; } = "";
    public int StatusCode { get; set; }
    public string? ResponseJson { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>Per-year counters for DossierNo / HouseCode (concurrency-safe via row lock).</summary>
public class Counter
{
    public string Key { get; set; } = "";
    public long Value { get; set; }
}
