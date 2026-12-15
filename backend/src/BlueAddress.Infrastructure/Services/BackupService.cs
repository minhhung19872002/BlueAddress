using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using BlueAddress.Application.Common;
using BlueAddress.Application.Settings;
using BlueAddress.Domain;
using BlueAddress.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace BlueAddress.Infrastructure.Services;

public record BackupDto(Guid Id, string Kind, string Status, DateTime StartedAt, DateTime? FinishedAt, long SizeBytes, string? Path,
    string? Message, DateTime? LastRestoreTestAt, string? LastRestoreTestResult, bool HasDb, bool HasFiles);
public record BackupOverview(List<BackupDto> Items, string Dir, long? DiskFreeBytes, long? DiskTotalBytes, int KeepDaily, int KeepWeekly, string Schedule);
public record RestorePrepared(string Token, DateTime ExpiresAt, string ConfirmText, string Summary);
public record RestoreBody(string Token, string ConfirmText);

/// <summary>
/// §17.5 Sao lưu, phục hồi: pg_dump -Fc (hangfire schema excluded) + mirror of the MinIO bucket into files.zip.
/// Daily 01:00 (Sunday = weekly), retention 14 daily / 8 weekly, weekly automatic restore test into a temporary DB,
/// two-step confirmed restore. PostgreSQL client tools run locally (production image) or via `docker exec`
/// (Backup:DockerContainer, Windows dev without pg tools).
/// </summary>
public class BackupService(AppDbContext db, IFileStorage storage, IConfiguration cfg, IServiceScopeFactory scopes, ICurrentUser me, ISettingsService settings, ILogger<BackupService> log)
{
    public const string DemoBaseline = "DemoBaseline";
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly ConcurrentDictionary<string, (Guid BackupId, Guid? UserId, DateTime Exp)> Tokens = new();

    private string Dir => Path.GetFullPath(cfg["Backup:Dir"] ?? "/backups");
    private int KeepDaily => cfg.GetValue("Backup:KeepDaily", 14);
    private int KeepWeekly => cfg.GetValue("Backup:KeepWeekly", 8);
    private int KeepManual => cfg.GetValue("Backup:KeepManual", 10);
    // From configuration: the DbContext's connection string loses the password once opened (Persist Security Info=false).
    private NpgsqlConnectionStringBuilder Conn => new(cfg.GetConnectionString("Default") ?? db.Database.GetConnectionString());

    public async Task<BackupOverview> ListAsync(CancellationToken ct)
    {
        // A dump captures its own row as "Running"; rows left running (crash, restore of such a dump) are closed here.
        await db.BackupJobs.Where(b => b.Status == "Running" && b.StartedAt < DateTime.UtcNow.AddHours(-2))
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, "Failed").SetProperty(b => b.Message, "Bị gián đoạn"), ct);
        var rows = await db.BackupJobs.AsNoTracking().OrderByDescending(b => b.StartedAt).Take(200).ToListAsync(ct);
        long? free = null, total = null;
        try
        {
            Directory.CreateDirectory(Dir);
            var d = new DriveInfo(System.IO.Path.GetPathRoot(Dir)!);
            free = d.AvailableFreeSpace; total = d.TotalSize;
        }
        catch { /* disk info unavailable */ }
        return new BackupOverview(rows.Select(ToDto).ToList(), Dir, free, total, KeepDaily, KeepWeekly, cfg["Jobs:BackupCron"] ?? "0 1 * * *");
    }

    private BackupDto ToDto(BackupJob b)
    {
        var folder = b.Path is null ? null : System.IO.Path.Combine(Dir, b.Path);
        return new BackupDto(b.Id, b.Kind, b.Status, b.StartedAt, b.FinishedAt, b.SizeBytes, b.Path, b.Message, b.LastRestoreTestAt, b.LastRestoreTestResult,
            folder is not null && File.Exists(System.IO.Path.Combine(folder, "db.dump")), folder is not null && File.Exists(System.IO.Path.Combine(folder, "files.zip")));
    }

    /// <summary>Hangfire daily job (01:00 VN): Sunday backups are kept as weekly.</summary>
    public Task ScheduledAsync(CancellationToken ct)
    {
        var vnNow = DateTime.UtcNow.AddHours(7);
        return RunAsync(vnNow.DayOfWeek == DayOfWeek.Sunday ? "Weekly" : "Daily", ct);
    }

    /// <summary>Creates a backup (db.dump + files.zip + manifest.json) and applies retention.</summary>
    public async Task<BackupDto> RunAsync(string kind, CancellationToken ct, bool includeFiles = true)
    {
        await Gate.WaitAsync(ct);
        try { return await RunLockedAsync(kind, includeFiles, ct); }
        finally { Gate.Release(); }
    }

    private async Task<BackupDto> RunLockedAsync(string kind, bool includeFiles, CancellationToken ct)
    {
        var job = new BackupJob { StartedAt = DateTime.UtcNow, Kind = kind, Status = "Running" };
        job.Path = $"{DateTime.UtcNow.AddHours(7):yyyyMMdd-HHmmss}_{kind}";
        db.BackupJobs.Add(job);
        await db.SaveChangesAsync(ct);
        var folder = System.IO.Path.Combine(Dir, job.Path);
        var sw = Stopwatch.StartNew();
        try
        {
            Directory.CreateDirectory(folder);
            var c = Conn;
            await RunToolAsync(cfg["Backup:PgDumpPath"] ?? "pg_dump",
                ["-Fc", "--no-owner", "--exclude-schema=hangfire", "-U", c.Username!, "-d", c.Database!, .. HostArgs(c)],
                stdoutFile: System.IO.Path.Combine(folder, "db.dump"), stdinFile: null, ct);
            var fileCount = 0;
            if (includeFiles)
            {
                await using var zf = File.Create(System.IO.Path.Combine(folder, "files.zip"));
                using var zip = new ZipArchive(zf, ZipArchiveMode.Create);
                await foreach (var key in storage.ListAsync("", ct))
                {
                    if (key.StartsWith("system/backups/", StringComparison.Ordinal)) continue;
                    await using var src = await storage.GetAsync(key, ct);
                    var entry = zip.CreateEntry(key, CompressionLevel.Fastest);
                    await using var dst = entry.Open();
                    await src.CopyToAsync(dst, ct);
                    fileCount++;
                }
            }
            var counts = await db.Database.SqlQueryRaw<long>("select count(*) as \"Value\" from houses").ToListAsync(ct);
            await File.WriteAllTextAsync(System.IO.Path.Combine(folder, "manifest.json"), JsonSerializer.Serialize(new
            {
                app = "BlueAddress", kind, createdAtUtc = job.StartedAt, database = c.Database, houses = counts.FirstOrDefault(), files = fileCount,
                dbSha256 = await Sha256Async(System.IO.Path.Combine(folder, "db.dump"), ct),
                migration = (await db.Database.GetAppliedMigrationsAsync(ct)).LastOrDefault(),
            }, new JsonSerializerOptions { WriteIndented = true }), ct);

            job.SizeBytes = new DirectoryInfo(folder).EnumerateFiles().Sum(f => f.Length);
            job.Status = "Succeeded";
            job.Message = $"CSDL + {fileCount} tệp, {sw.Elapsed.TotalSeconds:0.0} giây";
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Backup {Path} failed", job.Path);
            job.Status = "Failed";
            job.Message = Trim(ex.Message);
        }
        job.FinishedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        if (job.Status == "Succeeded") await ApplyRetentionAsync(ct);
        return ToDto(job);
    }

    /// <summary>Keep newest N per kind; DemoBaseline/PreRestore beyond the manual quota are pruned too.</summary>
    private async Task ApplyRetentionAsync(CancellationToken ct)
    {
        var all = await db.BackupJobs.OrderByDescending(b => b.StartedAt).ToListAsync(ct);
        var drop = new List<BackupJob>();
        drop.AddRange(all.Where(b => b.Kind == "Daily").Skip(KeepDaily));
        drop.AddRange(all.Where(b => b.Kind == "Weekly").Skip(KeepWeekly));
        drop.AddRange(all.Where(b => b.Kind is "Manual" or "PreRestore").Skip(KeepManual));
        drop.AddRange(all.Where(b => b.Kind == DemoBaseline).Skip(1));
        drop.AddRange(all.Where(b => b.Status == "Failed" && b.StartedAt < DateTime.UtcNow.AddDays(-KeepDaily)));
        foreach (var b in drop.Distinct())
        {
            if (b.Path is not null)
            {
                var folder = System.IO.Path.Combine(Dir, b.Path);
                try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch (Exception ex) { log.LogWarning(ex, "Cannot delete {Folder}", folder); }
            }
            db.BackupJobs.Remove(b);
        }
        if (drop.Count > 0) await db.SaveChangesAsync(ct);
    }

    public async Task<(Stream Stream, string Name, string ContentType)> DownloadAsync(Guid id, string part, CancellationToken ct)
    {
        var b = await db.BackupJobs.FindAsync([id], ct) ?? throw new NotFoundException("Không tìm thấy bản sao lưu");
        var name = part switch { "db" => "db.dump", "files" => "files.zip", "manifest" => "manifest.json", _ => throw new BusinessException("BACKUP_PART", "Phần cần tải: db, files hoặc manifest") };
        var path = System.IO.Path.Combine(Dir, b.Path ?? "-", name);
        if (!File.Exists(path)) throw new NotFoundException("Bản sao lưu không còn tệp này trên đĩa");
        return (File.OpenRead(path), $"{b.Path}_{name}", part == "manifest" ? "application/json" : "application/octet-stream");
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var b = await db.BackupJobs.FindAsync([id], ct) ?? throw new NotFoundException("Không tìm thấy bản sao lưu");
        if (b.Path is not null && Directory.Exists(System.IO.Path.Combine(Dir, b.Path))) Directory.Delete(System.IO.Path.Combine(Dir, b.Path), true);
        db.BackupJobs.Remove(b);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Restore step 1: issue a 5-minute token; the user must also type the backup name (step 2).</summary>
    public async Task<RestorePrepared> PrepareRestoreAsync(Guid id, CancellationToken ct)
    {
        var b = await db.BackupJobs.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Không tìm thấy bản sao lưu");
        if (b.Status != "Succeeded" || !File.Exists(System.IO.Path.Combine(Dir, b.Path!, "db.dump")))
            throw new BusinessException("BACKUP_UNUSABLE", "Bản sao lưu này không dùng được để phục hồi");
        foreach (var kv in Tokens.Where(t => t.Value.Exp < DateTime.UtcNow)) Tokens.TryRemove(kv.Key, out _);
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var exp = DateTime.UtcNow.AddMinutes(5);
        Tokens[token] = (id, me.UserId, exp);
        return new RestorePrepared(token, exp, b.Path!,
            $"Dữ liệu hiện tại sẽ bị thay bằng bản sao lưu {b.Path} ({b.StartedAt.AddHours(7):dd/MM/yyyy HH:mm}). Hệ thống tự sao lưu trạng thái hiện tại trước khi phục hồi.");
    }

    /// <summary>Restore step 2 (confirmed): pre-restore safety backup, pg_restore --clean, re-upload files, re-apply migrations.</summary>
    public async Task<string> RestoreAsync(Guid id, RestoreBody body, CancellationToken ct)
    {
        if (!Tokens.TryRemove(body.Token ?? "", out var t) || t.BackupId != id || t.Exp < DateTime.UtcNow || t.UserId != me.UserId)
            throw new BusinessException("RESTORE_TOKEN", "Phiên xác nhận phục hồi đã hết hạn, vui lòng thực hiện lại", 409);
        var b = await db.BackupJobs.AsNoTracking().FirstAsync(x => x.Id == id, ct);
        if (!string.Equals(body.ConfirmText?.Trim(), b.Path, StringComparison.Ordinal))
            throw new BusinessException("RESTORE_CONFIRM", "Nhập đúng tên bản sao lưu để xác nhận");
        var pre = await RunAsync("PreRestore", ct);
        if (pre.Status != "Succeeded") throw new BusinessException("RESTORE_PRE_BACKUP", "Không sao lưu được trạng thái hiện tại nên chưa phục hồi: " + pre.Message, 500);
        return await RestoreCoreAsync(b, me.UserId, ct);
    }

    /// <summary>§15 Chế độ trình diễn: restore the seed snapshot taken at startup (&lt; 30 s, no safety backup).</summary>
    public async Task<string> ResetDemoAsync(CancellationToken ct)
    {
        var b = await db.BackupJobs.AsNoTracking().Where(x => x.Kind == DemoBaseline && x.Status == "Succeeded").OrderByDescending(x => x.StartedAt).FirstOrDefaultAsync(ct)
            ?? throw new BusinessException("DEMO_NO_BASELINE", "Chưa có ảnh chụp dữ liệu demo ban đầu", 409);
        return await RestoreCoreAsync(b, me.UserId, ct);
    }

    /// <summary>Takes the demo baseline right after seeding (Demo environment).</summary>
    public async Task EnsureDemoBaselineAsync(CancellationToken ct)
    {
        if (await db.BackupJobs.AnyAsync(x => x.Kind == DemoBaseline && x.Status == "Succeeded", ct)) return;
        await RunAsync(DemoBaseline, ct);
    }

    private async Task<string> RestoreCoreAsync(BackupJob b, Guid? userId, CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        var sw = Stopwatch.StartNew();
        try
        {
            var folder = System.IO.Path.Combine(Dir, b.Path!);
            // backup_jobs must survive the restore (it describes backups newer than the dump).
            var jobs = await db.BackupJobs.AsNoTracking().ToListAsync(ct);
            var c = Conn;
            var dump = System.IO.Path.Combine(folder, "db.dump");
            // Keep installed extensions (PostGIS…): dropping/recreating them in a live database changes type/operator OIDs cached by
            // every open session. Restore the table of contents minus EXTENSION entries.
            var tocLocal = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"ba-restore-{Guid.NewGuid():N}.list");
            await RunToolAsync(cfg["Backup:PgRestorePath"] ?? "pg_restore", ["-l"], stdoutFile: tocLocal, stdinFile: dump, ct);
            var toc = (await File.ReadAllLinesAsync(tocLocal, ct)).Where(l => !IsExtensionEntry(l));
            await File.WriteAllLinesAsync(tocLocal, toc, ct);
            var tocPath = await PlaceFileForToolAsync(tocLocal, ct);
            await RunToolAsync(cfg["Backup:PgRestorePath"] ?? "pg_restore",
                ["--clean", "--if-exists", "--no-owner", "--single-transaction", "-L", tocPath, "-U", c.Username!, "-d", c.Database!, .. HostArgs(c)],
                stdoutFile: null, stdinFile: dump, ct);
            File.Delete(tocLocal);
            NpgsqlConnection.ClearAllPools();
            settings.Invalidate();

            var files = 0;
            var zipPath = System.IO.Path.Combine(folder, "files.zip");
            if (File.Exists(zipPath))
            {
                using var zip = ZipFile.OpenRead(zipPath);
                foreach (var e in zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name)))
                {
                    await using var s = e.Open();
                    var ms = new MemoryStream(); await s.CopyToAsync(ms, ct); ms.Position = 0;
                    await storage.PutAsync(e.FullName, ms, "application/octet-stream", ct);
                    files++;
                }
            }

            using var scope = scopes.CreateScope();
            var fresh = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            fresh.EnterSystemScope();
            await fresh.Database.MigrateAsync(ct);
            await fresh.Database.ExecuteSqlRawAsync("delete from backup_jobs", ct);
            fresh.BackupJobs.AddRange(jobs);
            fresh.AuditLogs.Add(new AuditLog
            {
                At = DateTime.UtcNow, UserId = userId, Action = b.Kind == DemoBaseline ? "DemoReset" : "Restore", EntityType = nameof(BackupJob), EntityId = b.Id.ToString(),
                AfterJson = JsonSerializer.Serialize(new { backup = b.Path, files, seconds = Math.Round(sw.Elapsed.TotalSeconds, 1) }),
            });
            await fresh.SaveChangesAsync(ct);
            return $"Đã phục hồi {b.Path} ({files} tệp) trong {sw.Elapsed.TotalSeconds:0.0} giây";
        }
        finally { Gate.Release(); }
    }

    /// <summary>Weekly (Sunday 03:00): restore the newest backup into a temporary database and check row counts.</summary>
    public async Task RestoreTestAsync(CancellationToken ct)
    {
        var b = await db.BackupJobs.Where(x => x.Status == "Succeeded" && x.Kind != DemoBaseline).OrderByDescending(x => x.StartedAt).FirstOrDefaultAsync(ct);
        if (b is null) return;
        var c = Conn;
        var testDb = $"{c.Database}_restoretest";
        var sw = Stopwatch.StartNew();
        string result;
        try
        {
            await AdminSqlAsync($"drop database if exists \"{testDb}\" with (force)", ct);
            await AdminSqlAsync($"create database \"{testDb}\"", ct);
            await RunToolAsync(cfg["Backup:PgRestorePath"] ?? "pg_restore", ["--no-owner", "-U", c.Username!, "-d", testDb, .. HostArgs(c)],
                stdoutFile: null, stdinFile: System.IO.Path.Combine(Dir, b.Path!, "db.dump"), ct);
            var tc = new NpgsqlConnectionStringBuilder(c.ConnectionString) { Database = testDb, Pooling = false };
            await using var conn = new NpgsqlConnection(tc.ConnectionString);
            await conn.OpenAsync(ct);
            await using var cmd = new NpgsqlCommand("select (select count(*) from houses), (select count(*) from streets), (select count(*) from users), postgis_version()", conn);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            await r.ReadAsync(ct);
            result = $"Thành công: {r.GetInt64(0)} nhà, {r.GetInt64(1)} tuyến, {r.GetInt64(2)} người dùng, PostGIS {r.GetString(3).Split(' ')[0]} ({sw.Elapsed.TotalSeconds:0.0} giây)";
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Restore test failed");
            result = "Thất bại: " + Trim(ex.Message);
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            try { await AdminSqlAsync($"drop database if exists \"{testDb}\" with (force)", ct); } catch { /* best effort */ }
        }
        b.LastRestoreTestAt = DateTime.UtcNow;
        b.LastRestoreTestResult = result;
        await db.SaveChangesAsync(ct);
    }

    private async Task AdminSqlAsync(string sql, CancellationToken ct)
    {
        var a = new NpgsqlConnectionStringBuilder(Conn.ConnectionString) { Database = "postgres", Pooling = false };
        await using var conn = new NpgsqlConnection(a.ConnectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>
    /// TOC lines such as "3; 3079 16385 EXTENSION - postgis", "4; 0 0 COMMENT - EXTENSION postgis", "13; 2615 19300 SCHEMA - tiger"
    /// (schemas created with the PostGIS image hold extension objects; application tables live in public).
    /// </summary>
    private static bool IsExtensionEntry(string line) =>
        System.Text.RegularExpressions.Regex.IsMatch(line, @"^\d+;\s+\d+\s+\d+\s+(EXTENSION|COMMENT - EXTENSION|SCHEMA|COMMENT - SCHEMA)\b");

    /// <summary>Returns a path the tool can read: the local path, or a copy inside the DB container (docker exec mode).</summary>
    private async Task<string> PlaceFileForToolAsync(string localPath, CancellationToken ct)
    {
        var container = cfg["Backup:DockerContainer"];
        if (string.IsNullOrEmpty(container)) return localPath;
        var remote = "/tmp/" + System.IO.Path.GetFileName(localPath);
        var psi = new ProcessStartInfo("docker") { RedirectStandardInput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "exec", "-i", container, "sh", "-c", $"cat > {remote}" }) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        await using (var f = File.OpenRead(localPath)) await f.CopyToAsync(p.StandardInput.BaseStream, ct);
        p.StandardInput.Close();
        await p.WaitForExitAsync(ct);
        if (p.ExitCode != 0) throw new InvalidOperationException("Không chép được danh mục phục hồi vào container: " + await p.StandardError.ReadToEndAsync(ct));
        return remote;
    }

    private string[] HostArgs(NpgsqlConnectionStringBuilder c) =>
        string.IsNullOrEmpty(cfg["Backup:DockerContainer"]) ? ["-h", c.Host!, "-p", c.Port.ToString()] : [];

    /// <summary>Runs a PostgreSQL client tool, directly or inside the DB container (docker exec -i).</summary>
    private async Task RunToolAsync(string tool, string[] args, string? stdoutFile, string? stdinFile, CancellationToken ct)
    {
        var container = cfg["Backup:DockerContainer"];
        var psi = new ProcessStartInfo { RedirectStandardError = true, RedirectStandardOutput = stdoutFile is not null, RedirectStandardInput = stdinFile is not null, UseShellExecute = false };
        if (string.IsNullOrEmpty(container))
        {
            psi.FileName = tool;
            foreach (var a in args) psi.ArgumentList.Add(a);
            psi.Environment["PGPASSWORD"] = Conn.Password ?? "";
        }
        else
        {
            psi.FileName = "docker";
            foreach (var a in new[] { "exec", "-i", "-e", "PGPASSWORD=" + (Conn.Password ?? ""), container, System.IO.Path.GetFileName(tool) }.Concat(args)) psi.ArgumentList.Add(a);
        }
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Không chạy được " + tool);
        var errTask = p.StandardError.ReadToEndAsync(ct);
        Task io = Task.CompletedTask;
        if (stdoutFile is not null)
            io = Task.Run(async () => { await using var f = File.Create(stdoutFile); await p.StandardOutput.BaseStream.CopyToAsync(f, ct); }, ct);
        if (stdinFile is not null)
            io = Task.Run(async () => { await using (var f = File.OpenRead(stdinFile)) await f.CopyToAsync(p.StandardInput.BaseStream, ct); p.StandardInput.Close(); }, ct);
        await io;
        await p.WaitForExitAsync(ct);
        var err = await errTask;
        if (p.ExitCode != 0) throw new InvalidOperationException($"{System.IO.Path.GetFileName(tool)} lỗi (mã {p.ExitCode}): {Trim(err)}");
    }

    private static async Task<string> Sha256Async(string path, CancellationToken ct)
    {
        await using var f = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(f, ct)).ToLowerInvariant();
    }

    private static string Trim(string s) => s.Length > 500 ? s[..500] : s;
}
