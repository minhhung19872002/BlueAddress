using System.Text.Json;
using BlueAddress.Application.Common;
using BlueAddress.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NetTopologySuite.Geometries;

namespace BlueAddress.Infrastructure.Persistence;

/// <summary>
/// QT-07: automatic audit for Create/Update/Delete (soft delete) with before/after JSON of changed fields only;
/// masks CCCD / phone. Also stamps audit columns and writes HS-06 per-field house change log.
/// </summary>
public class AuditInterceptor(ICurrentUser user, Services.RuleCheckTrigger ruleCheck) : SaveChangesInterceptor
{
    /// <summary>Bulk seed / import undo may suppress per-row audit entries (a summary entry is written instead).</summary>
    public static readonly AsyncLocal<bool> Suppress = new();

    public static readonly JsonSerializerOptions JsonOpts = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly HashSet<Type> Skip =
    [
        typeof(AuditLog), typeof(Notification), typeof(RefreshToken), typeof(ClientTelemetry), typeof(IdempotencyRecord), typeof(ApiCallLog),
        typeof(Counter), typeof(HouseChangeLog), typeof(HouseReviewEvent), typeof(HouseAddressHistory), typeof(HouseLocationHistory),
        typeof(FieldTaskEvent), typeof(HousePlateEvent), typeof(RuleWarning), typeof(BackupJob), typeof(NumberingPlanItem),
    ];

    private static readonly HashSet<string> HouseLogSkip =
    [
        nameof(House.UpdatedAt), nameof(House.UpdatedBy), nameof(House.Version), nameof(House.OwnerIdNumberHash), nameof(House.OwnerPhoneHash),
        nameof(House.OwnerNameUnaccent), nameof(House.StandardizedAddressJson), nameof(House.HasRuleWarning), nameof(House.DistanceToStreetM),
    ];

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData e, InterceptionResult<int> result, CancellationToken ct = default)
    {
        if (e.Context is not null) Process(e.Context);
        return base.SavingChangesAsync(e, result, ct);
    }

    public override InterceptionResult<int> SavingChanges(DbContextEventData e, InterceptionResult<int> result)
    {
        if (e.Context is not null) Process(e.Context);
        return base.SavingChanges(e, result);
    }

    private void Process(DbContext ctx)
    {
        var now = DateTime.UtcNow;
        var uid = user.UserId;
        var logs = new List<AuditLog>();
        var houseLogs = new List<HouseChangeLog>();

        foreach (var entry in ctx.ChangeTracker.Entries().ToList())
        {
            if (entry.State is EntityState.Detached or EntityState.Unchanged) continue;

            if (entry.Entity is AuditableEntity ae)
            {
                switch (entry.State)
                {
                    case EntityState.Added:
                        if (ae.CreatedAt == default) ae.CreatedAt = now;
                        ae.CreatedBy ??= uid;
                        break;
                    case EntityState.Modified:
                        ae.UpdatedAt = now; ae.UpdatedBy = uid;
                        break;
                    case EntityState.Deleted:
                        // Soft delete (SPEC §3.4)
                        entry.State = EntityState.Modified;
                        ae.IsDeleted = true; ae.DeletedAt = now; ae.DeletedBy = uid;
                        break;
                }
            }

            if (entry.Entity is House && (entry.State != EntityState.Modified || entry.Properties.Any(p => p.IsModified && p.Metadata.Name != nameof(House.HasRuleWarning))))
                ruleCheck.Request();

            var type = entry.Entity.GetType();
            if (Suppress.Value || Skip.Contains(type)) continue;

            string action;
            Dictionary<string, object?>? before = null, after = null;
            switch (entry.State)
            {
                case EntityState.Added:
                    action = "Create";
                    after = entry.Properties.Where(p => p.CurrentValue is not null && !IsNoise(p.Metadata.Name)).ToDictionary(p => p.Metadata.Name, p => Val(p.Metadata.Name, p.CurrentValue));
                    break;
                case EntityState.Deleted:
                    action = "HardDelete";
                    before = entry.Properties.Where(p => !IsNoise(p.Metadata.Name)).ToDictionary(p => p.Metadata.Name, p => Val(p.Metadata.Name, p.OriginalValue));
                    break;
                default:
                    var changed = entry.Properties.Where(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue) && !IsNoise(p.Metadata.Name)).ToList();
                    if (changed.Count == 0) continue;
                    action = changed.Any(p => p.Metadata.Name == nameof(ISoftDelete.IsDeleted) && p.CurrentValue is true) ? "Delete" : "Update";
                    before = changed.ToDictionary(p => p.Metadata.Name, p => Val(p.Metadata.Name, p.OriginalValue));
                    after = changed.ToDictionary(p => p.Metadata.Name, p => Val(p.Metadata.Name, p.CurrentValue));
                    if (entry.Entity is House house && action == "Update")
                        foreach (var p in changed.Where(p => !HouseLogSkip.Contains(p.Metadata.Name)))
                            houseLogs.Add(new HouseChangeLog
                            {
                                HouseId = house.Id, Field = p.Metadata.Name, OldValue = Str(Val(p.Metadata.Name, p.OriginalValue)),
                                NewValue = Str(Val(p.Metadata.Name, p.CurrentValue)), ChangedBy = uid, ChangedByName = user.FullName ?? user.Username, ChangedAt = now,
                            });
                    break;
            }

            var id = entry.Properties.FirstOrDefault(p => p.Metadata.IsPrimaryKey())?.CurrentValue?.ToString();
            logs.Add(new AuditLog
            {
                At = now, UserId = uid, Username = user.Username, Ip = user.Ip, UserAgent = Trunc(user.UserAgent, 300),
                EntityType = type.Name, EntityId = id, Action = action,
                BeforeJson = before is null ? null : JsonSerializer.Serialize(before, JsonOpts),
                AfterJson = after is null ? null : JsonSerializer.Serialize(after, JsonOpts),
            });
        }

        if (logs.Count > 0) ctx.Set<AuditLog>().AddRange(logs);
        if (houseLogs.Count > 0) ctx.Set<HouseChangeLog>().AddRange(houseLogs);
    }

    private static bool IsNoise(string name) => name is nameof(AuditableEntity.Version) or nameof(AuditableEntity.UpdatedAt) or nameof(AuditableEntity.UpdatedBy)
        or nameof(User.PasswordHash) or nameof(User.PasswordHistory) or nameof(User.LastLoginAt) or nameof(User.FailedLoginCount) or nameof(User.LockoutEnd) or nameof(House.OwnerNameUnaccent);

    /// <summary>Mask PII (CCCD / phone) — encrypted/hashed values are never written to the audit log.</summary>
    private static object? Val(string name, object? v)
    {
        if (v is null) return null;
        if (name.Contains("IdNumber") || name.Contains("Phone", StringComparison.Ordinal) && (name.EndsWith("Enc") || name.EndsWith("Hash"))) return "***";
        if (name.EndsWith("Enc") || name.EndsWith("Hash") || name == nameof(ApiClient.SecretHash)) return "***";
        if (name == nameof(User.Phone) && v is string ph) return VnText.MaskPhone(ph);
        return v switch
        {
            Geometry g => g.AsText(),
            DateTime d => d.ToString("O"),
            Enum en => en.ToString(),
            _ => v,
        };
    }

    private static string? Str(object? v) => v switch { null => null, string s => s, _ => JsonSerializer.Serialize(v, JsonOpts).Trim('"') };
    private static string? Trunc(string? s, int n) => s is null ? null : s.Length <= n ? s : s[..n];
}
