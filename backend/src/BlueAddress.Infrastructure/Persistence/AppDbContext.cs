using System.Text;
using BlueAddress.Application.Common;
using BlueAddress.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.EntityFrameworkCore.Metadata;

namespace BlueAddress.Infrastructure.Persistence;

public class AppDbContext : DbContext, IAppDbContext
{
    private readonly ICurrentUser? _user;

    public AppDbContext(DbContextOptions<AppDbContext> options, ICurrentUser? user = null) : base(options)
    {
        _user = user;
        ResolveScope();
    }

    // ----- QT-06 data scope (evaluated per query as parameters) -----
    public bool ScopeAll { get; private set; }
    public Guid ScopeCommuneId { get; private set; }
    public Guid? ScopeHamletId { get; private set; }
    public Guid ScopeUserId { get; private set; }

    private void ResolveScope()
    {
        if (_user is null || !_user.IsAuthenticated)
        {
            // Background jobs / design time: no HTTP user → system scope is opted into explicitly via EnterSystemScope.
            ScopeAll = _user is null || _user.IsSystemProcess();
            return;
        }
        ScopeUserId = _user.UserId ?? Guid.Empty;
        if (_user.ScopeUnresolved) { ScopeAll = false; ScopeCommuneId = Guid.Empty; return; } // deny by default
        if (_user.Level == AccountLevel.System) { ScopeAll = true; return; }
        ScopeCommuneId = _user.CommuneId ?? Guid.Empty;
        ScopeHamletId = _user.Level == AccountLevel.Hamlet ? _user.HamletId ?? Guid.Empty : null;
    }

    /// <summary>Used by public portal, integration API and jobs that apply their own restrictions.</summary>
    public void EnterSystemScope() => ScopeAll = true;

    public DbSet<AdminUnit> AdminUnits => Set<AdminUnit>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<Street> Streets => Set<Street>();
    public DbSet<StreetHamlet> StreetHamlets => Set<StreetHamlet>();
    public DbSet<StreetSign> StreetSigns => Set<StreetSign>();
    public DbSet<BuildingType> BuildingTypes => Set<BuildingType>();
    public DbSet<UsageStatus> UsageStatuses => Set<UsageStatus>();
    public DbSet<RecordStatus> RecordStatuses => Set<RecordStatus>();
    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();
    public DbSet<House> Houses => Set<House>();
    public DbSet<HouseAddressHistory> HouseAddressHistory => Set<HouseAddressHistory>();
    public DbSet<HouseChangeLog> HouseChangeLogs => Set<HouseChangeLog>();
    public DbSet<HousePhoto> HousePhotos => Set<HousePhoto>();
    public DbSet<HouseReviewEvent> HouseReviewEvents => Set<HouseReviewEvent>();
    public DbSet<HouseLocationHistory> HouseLocationHistory => Set<HouseLocationHistory>();
    public DbSet<RuleWarning> RuleWarnings => Set<RuleWarning>();
    public DbSet<NumberingPlan> NumberingPlans => Set<NumberingPlan>();
    public DbSet<NumberingPlanItem> NumberingPlanItems => Set<NumberingPlanItem>();
    public DbSet<HousePlate> HousePlates => Set<HousePlate>();
    public DbSet<HousePlateEvent> HousePlateEvents => Set<HousePlateEvent>();
    public DbSet<Campaign> Campaigns => Set<Campaign>();
    public DbSet<Zone> Zones => Set<Zone>();
    public DbSet<ZoneStreet> ZoneStreets => Set<ZoneStreet>();
    public DbSet<FieldTask> FieldTasks => Set<FieldTask>();
    public DbSet<FieldTaskEvent> FieldTaskEvents => Set<FieldTaskEvent>();
    public DbSet<FieldTaskHouse> FieldTaskHouses => Set<FieldTaskHouse>();
    public DbSet<DailyPlan> DailyPlans => Set<DailyPlan>();
    public DbSet<AdminDossier> AdminDossiers => Set<AdminDossier>();
    public DbSet<DossierStepRecord> DossierSteps => Set<DossierStepRecord>();
    public DbSet<DossierAttachment> DossierAttachments => Set<DossierAttachment>();
    public DbSet<DossierNote> DossierNotes => Set<DossierNote>();
    public DbSet<CitizenFeedback> CitizenFeedback => Set<CitizenFeedback>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<Reminder> Reminders => Set<Reminder>();
    public DbSet<ImportBatch> ImportBatches => Set<ImportBatch>();
    public DbSet<ImportMappingTemplate> ImportMappingTemplates => Set<ImportMappingTemplate>();
    public DbSet<BackupJob> BackupJobs => Set<BackupJob>();
    public DbSet<ClientTelemetry> ClientTelemetry => Set<ClientTelemetry>();
    public DbSet<ApiClient> ApiClients => Set<ApiClient>();
    public DbSet<ApiCallLog> ApiCallLogs => Set<ApiCallLog>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();
    public DbSet<Counter> Counters => Set<Counter>();

    public Task<int> SaveChangesAsync(CancellationToken ct = default) => base.SaveChangesAsync(ct);

    public async Task<long> NextCounterAsync(string key, CancellationToken ct = default)
    {
        // Atomic UPSERT: safe under concurrency (row lock held for the statement).
        var conn = Database.GetDbConnection();
        var close = conn.State != System.Data.ConnectionState.Open;
        if (close) await conn.OpenAsync(ct);
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = Database.CurrentTransaction?.GetDbTransaction();
            cmd.CommandText = "INSERT INTO counters (key, value) VALUES (@k, 1) ON CONFLICT (key) DO UPDATE SET value = counters.value + 1 RETURNING value";
            var p = cmd.CreateParameter(); p.ParameterName = "k"; p.Value = key; cmd.Parameters.Add(p);
            return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
        }
        finally { if (close) await conn.CloseAsync(); }
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder b)
    {
        b.Properties<Enum>().HaveConversion<string>().HaveMaxLength(40);
        b.Properties<DateTime>().HaveColumnType("timestamp with time zone");
    }

    protected override void OnModelCreating(ModelBuilder mb)
    {
        mb.HasPostgresExtension("postgis");
        mb.HasPostgresExtension("pg_trgm");
        mb.HasPostgresExtension("unaccent");

        mb.Entity<Permission>().HasKey(p => p.Code);
        mb.Entity<RolePermission>().HasKey(x => new { x.RoleId, x.PermissionCode });
        mb.Entity<UserRole>().HasKey(x => new { x.UserId, x.RoleId });
        mb.Entity<StreetHamlet>().HasKey(x => new { x.StreetId, x.HamletId });
        mb.Entity<ZoneStreet>().HasKey(x => new { x.ZoneId, x.StreetId });
        mb.Entity<FieldTaskHouse>().HasKey(x => new { x.TaskId, x.HouseId });
        mb.Entity<SystemSetting>().HasKey(x => x.Key);
        mb.Entity<SystemSetting>().Property(x => x.ValueJson).HasColumnType("jsonb");
        mb.Entity<IdempotencyRecord>().HasKey(x => x.Key);
        mb.Entity<Counter>().HasKey(x => x.Key);

        mb.Entity<User>().HasIndex(u => u.Username).IsUnique();
        mb.Entity<User>().HasMany(u => u.UserRoles).WithOne(ur => ur.User).HasForeignKey(ur => ur.UserId);
        mb.Entity<Role>().HasIndex(r => r.Code).IsUnique();
        mb.Entity<Role>().HasMany(r => r.RolePermissions).WithOne(rp => rp.Role).HasForeignKey(rp => rp.RoleId);
        mb.Entity<RefreshToken>().HasIndex(t => t.TokenHash).IsUnique();
        mb.Entity<RefreshToken>().HasIndex(t => t.FamilyId);
        mb.Entity<AdminUnit>().HasIndex(a => a.Code).IsUnique();

        mb.Entity<Street>().HasIndex(s => new { s.AdminUnitId, s.Code }).IsUnique();
        mb.Entity<Street>().HasIndex(s => s.Name).HasMethod("gin").HasOperators("gin_trgm_ops");
        mb.Entity<Street>().HasMany(s => s.Hamlets).WithOne().HasForeignKey(h => h.StreetId);
        mb.Entity<Street>().HasOne(s => s.ParentStreet).WithMany().HasForeignKey(s => s.ParentStreetId);

        var h = mb.Entity<House>();
        h.HasIndex(x => x.HouseCode).IsUnique();
        h.HasIndex(x => x.QrToken).IsUnique();
        h.HasIndex(x => new { x.CommuneId, x.HamletId });
        h.HasIndex(x => new { x.StreetId, x.CurrentNumber });
        h.HasIndex(x => x.OwnerIdNumberHash);
        h.HasIndex(x => x.OwnerPhoneHash);
        h.HasIndex(x => x.NumberStatus);
        h.HasIndex(x => x.ReviewStage);
        h.HasIndex(x => x.UpdatedAt);
        h.HasIndex(x => x.OwnerNameUnaccent).HasMethod("gin").HasOperators("gin_trgm_ops");
        h.HasMany(x => x.Photos).WithOne().HasForeignKey(p => p.HouseId);
        h.HasOne(x => x.Street).WithMany().HasForeignKey(x => x.StreetId);
        h.HasOne(x => x.Hamlet).WithMany().HasForeignKey(x => x.HamletId);
        h.HasOne(x => x.Status).WithMany().HasForeignKey(x => x.StatusId);

        mb.Entity<HouseAddressHistory>().HasIndex(x => x.HouseId);
        mb.Entity<HouseChangeLog>().HasIndex(x => x.HouseId);
        mb.Entity<HouseReviewEvent>().HasIndex(x => x.HouseId);
        mb.Entity<HouseLocationHistory>().HasIndex(x => x.HouseId);
        mb.Entity<RuleWarning>().HasIndex(x => x.Fingerprint).IsUnique();
        mb.Entity<RuleWarning>().HasIndex(x => new { x.CommuneId, x.Status });
        mb.Entity<NumberingPlan>().HasMany(p => p.Items).WithOne().HasForeignKey(i => i.PlanId);
        mb.Entity<NumberingPlanItem>().HasIndex(i => new { i.PlanId, i.HouseId }).IsUnique();
        mb.Entity<HousePlate>().HasIndex(p => p.HouseId);
        mb.Entity<HousePlateEvent>().HasIndex(p => p.PlateId);
        mb.Entity<Zone>().HasMany(z => z.Streets).WithOne().HasForeignKey(s => s.ZoneId);
        mb.Entity<FieldTask>().HasOne(t => t.Assignee).WithMany().HasForeignKey(t => t.AssigneeUserId).OnDelete(DeleteBehavior.Restrict);
        mb.Entity<FieldTask>().HasIndex(t => t.AssigneeUserId);
        mb.Entity<FieldTaskEvent>().HasIndex(t => t.TaskId);
        mb.Entity<AdminDossier>().HasIndex(d => d.DossierNo).IsUnique();
        mb.Entity<AdminDossier>().HasIndex(d => d.TrackingCode).IsUnique();
        mb.Entity<AdminDossier>().HasMany(d => d.Steps).WithOne().HasForeignKey(s => s.DossierId);
        mb.Entity<CitizenFeedback>().HasIndex(d => d.TrackingCode).IsUnique();
        mb.Entity<AuditLog>().HasIndex(a => a.At);
        mb.Entity<AuditLog>().HasIndex(a => new { a.EntityType, a.EntityId });
        mb.Entity<Notification>().HasIndex(n => new { n.UserId, n.IsRead });
        mb.Entity<ApiClient>().HasIndex(a => a.ClientId).IsUnique();
        mb.Entity<ClientTelemetry>().HasIndex(a => a.At);
        mb.Entity<ApiCallLog>().HasIndex(a => new { a.ApiClientId, a.At });
        mb.Entity<ApiCallLog>().HasIndex(a => a.At);

        foreach (var et in mb.Model.GetEntityTypes())
        {
            if (typeof(AuditableEntity).IsAssignableFrom(et.ClrType))
                mb.Entity(et.ClrType).Property(nameof(AuditableEntity.Version)).IsRowVersion();
        }

        // Soft delete filters + QT-06 scope filters
        mb.Entity<House>().HasQueryFilter(x => !x.IsDeleted && (ScopeAll ||
            (x.CommuneId == ScopeCommuneId && (ScopeHamletId == null || x.HamletId == ScopeHamletId ||
                FieldTaskHouses.Any(t => t.HouseId == x.Id && FieldTasks.Any(ft => ft.Id == t.TaskId && ft.AssigneeUserId == ScopeUserId))))));
        mb.Entity<Street>().HasQueryFilter(x => !x.IsDeleted && (ScopeAll || x.AdminUnitId == ScopeCommuneId));
        mb.Entity<AdminDossier>().HasQueryFilter(x => !x.IsDeleted && (ScopeAll || x.CommuneId == ScopeCommuneId));
        mb.Entity<Campaign>().HasQueryFilter(x => !x.IsDeleted && (ScopeAll || x.CommuneId == ScopeCommuneId));
        mb.Entity<FieldTask>().HasQueryFilter(x => !x.IsDeleted && (ScopeAll || ScopeHamletId == null || x.AssigneeUserId == ScopeUserId));
        mb.Entity<NumberingPlan>().HasQueryFilter(x => !x.IsDeleted && (ScopeAll || x.CommuneId == ScopeCommuneId));
        mb.Entity<RuleWarning>().HasQueryFilter(x => ScopeAll || x.CommuneId == ScopeCommuneId);
        foreach (var t in new[] { typeof(AdminUnit), typeof(Department), typeof(User), typeof(Role), typeof(StreetSign), typeof(BuildingType),
                     typeof(UsageStatus), typeof(RecordStatus), typeof(HousePlate), typeof(Zone), typeof(CitizenFeedback), typeof(ApiClient) })
            SoftDeleteFilter(mb, t);
        mb.Entity<HousePhoto>().HasQueryFilter(p => !p.IsDeleted);

        // GIST index for every geometry column (SPEC §4)
        foreach (var et in mb.Model.GetEntityTypes().ToList())
            foreach (var prop in et.ClrType.GetProperties().Where(pi => typeof(NetTopologySuite.Geometries.Geometry).IsAssignableFrom(pi.PropertyType)))
                mb.Entity(et.ClrType).HasIndex(prop.Name).HasMethod("gist");

        ApplySnakeCase(mb);
    }

    private static void SoftDeleteFilter(ModelBuilder mb, Type t)
    {
        var p = System.Linq.Expressions.Expression.Parameter(t, "e");
        var body = System.Linq.Expressions.Expression.Not(System.Linq.Expressions.Expression.Property(p, nameof(ISoftDelete.IsDeleted)));
        mb.Entity(t).HasQueryFilter(System.Linq.Expressions.Expression.Lambda(body, p));
    }

    private static void ApplySnakeCase(ModelBuilder mb)
    {
        foreach (var et in mb.Model.GetEntityTypes())
        {
            et.SetTableName(TableName(et));
            foreach (var p in et.GetProperties())
                if (p.Name != nameof(AuditableEntity.Version)) p.SetColumnName(Snake(p.Name));
            foreach (var k in et.GetKeys()) k.SetName(Snake(k.GetName() ?? ""));
            foreach (var fk in et.GetForeignKeys()) fk.SetConstraintName(Snake(fk.GetConstraintName() ?? ""));
            foreach (var ix in et.GetIndexes()) ix.SetDatabaseName(Snake(ix.GetDatabaseName() ?? ""));
        }
    }

    private static string TableName(IMutableEntityType et) => et.ClrType.Name switch
    {
        nameof(HouseAddressHistory) => "house_address_history",
        nameof(HouseLocationHistory) => "house_location_history",
        nameof(HouseChangeLog) => "house_change_log",
        nameof(CitizenFeedback) => "citizen_feedback",
        nameof(ClientTelemetry) => "client_telemetry",
        nameof(DossierStepRecord) => "dossier_steps",
        nameof(UsageStatus) => "usage_statuses",
        nameof(ImportBatch) => "import_batches",
        nameof(RecordStatus) => "record_statuses",
        _ => Snake(et.ClrType.Name) + "s",
    };

    public static string Snake(string name)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (char.IsUpper(c))
            {
                if (i > 0 && (char.IsLower(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1]) && char.IsUpper(name[i - 1])))) sb.Append('_');
                sb.Append(char.ToLowerInvariant(c));
            }
            else sb.Append(c);
        }
        return sb.ToString();
    }
}

public static class CurrentUserExtensions
{
    /// <summary>Hangfire jobs and seeders run without an HTTP user and get system scope.</summary>
    public static bool IsSystemProcess(this ICurrentUser u) => !u.IsAuthenticated && u.Ip is null;
}
