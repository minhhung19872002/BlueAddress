using BlueAddress.Application.Common;
using BlueAddress.Domain;
using BlueAddress.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BlueAddress.Infrastructure.Services;

public record PlateQuery(string? Status, Guid? HamletId, Guid? StreetId, string? Search, Guid? TaskId, int Page = 1, int PageSize = 50);
public record IssuePlateRequest(Guid HouseId, PlateIssueType IssueType, string? Note);
public record RevokePlateRequest(string Reason, bool Cancel = false);

/// <summary>Result of an install confirmation (BS-02 / DD-08). Idempotent by <c>ClientId</c>.</summary>
public record InstallPlateInput(bool Installed, string? Reason, double? Lng, double? Lat, Guid? TaskId, Guid? ClientId, DateTime? At);

/// <summary>BS-01..04 Biển số nhà: cấp mới / cấp đổi / cấp lại, xác nhận gắn, thu hồi / hủy, vòng đời.</summary>
public class PlateService(AppDbContext db, ICurrentUser me, PhotoService photos, INotifier notifier)
{
    public IQueryable<HousePlate> Filtered(PlateQuery q)
    {
        // Join houses so the QT-06 house scope filter applies to plates too.
        var plates = db.HousePlates.Where(p => !p.IsDeleted && db.Houses.Any(h => h.Id == p.HouseId));
        if (!string.IsNullOrWhiteSpace(q.Status))
        {
            var sts = q.Status.Split(',').Select(s => Enum.TryParse<PlateStatus>(s, true, out var v) ? v : (PlateStatus?)null).Where(v => v is not null).Select(v => v!.Value).ToList();
            plates = plates.Where(p => sts.Contains(p.Status));
        }
        if (q.HamletId is { } hid) plates = plates.Where(p => p.House!.HamletId == hid);
        if (q.StreetId is { } sid) plates = plates.Where(p => p.House!.StreetId == sid);
        if (q.TaskId is { } tid) plates = plates.Where(p => db.FieldTaskHouses.Any(t => t.TaskId == tid && t.HouseId == p.HouseId));
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var s = q.Search.Trim().ToUpperInvariant();
            plates = plates.Where(p => p.PlateNumber.ToUpper().Contains(s) || p.House!.HouseCode.ToUpper().Contains(s) || (p.House.CurrentNumber != null && p.House.CurrentNumber == s));
        }
        return plates;
    }

    public async Task<object> ListAsync(PlateQuery q, CancellationToken ct = default)
    {
        var f = Filtered(q);
        var total = await f.CountAsync(ct);
        var byStatus = await Filtered(q with { Status = null }).GroupBy(p => p.Status).Select(g => new { Status = g.Key.ToString(), Count = g.Count() }).ToListAsync(ct);
        var size = Math.Clamp(q.PageSize, 1, 500);
        var items = await Project(f.OrderByDescending(p => p.IssuedAt).ThenBy(p => p.PlateNumber).Skip((Math.Max(1, q.Page) - 1) * size).Take(size)).ToListAsync(ct);
        return new { total, items, byStatus };
    }

    public IQueryable<PlateRow> Project(IQueryable<HousePlate> q) => q.Select(p => new PlateRow(
        p.Id, p.PlateNumber, p.IssueType.ToString(), p.Status.ToString(), p.IssuedAt, p.InstalledAt, p.NotInstalledReason, p.RevokedAt, p.RevokeReason,
        p.HouseId, p.House!.HouseCode, p.House.CurrentNumber, p.House.Street != null ? p.House.Street.Name : p.House.RawStreetName,
        p.House.Hamlet != null ? p.House.Hamlet.Name : null, p.House.OwnerName, p.House.NewAddress,
        p.House.Location != null ? p.House.Location.X : null, p.House.Location != null ? p.House.Location.Y : null,
        p.Location != null ? p.Location.X : null, p.Location != null ? p.Location.Y : null, p.PhotoIds.Count, p.InstallTaskId));

    public async Task<object> GetAsync(Guid id, CancellationToken ct = default)
    {
        var row = await Project(Filtered(new PlateQuery(null, null, null, null, null)).Where(p => p.Id == id)).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Không tìm thấy biển số");
        var plate = await db.HousePlates.AsNoTracking().FirstAsync(p => p.Id == id, ct);
        var events = await db.HousePlateEvents.AsNoTracking().Where(e => e.PlateId == id).OrderBy(e => e.At)
            .Select(e => new { e.Id, From = e.FromStatus.ToString(), To = e.ToStatus.ToString(), e.Note, e.ByUserName, e.At }).ToListAsync(ct);
        var ph = await db.HousePhotos.AsNoTracking().Where(p => plate.PhotoIds.Contains(p.Id)).Select(p => new { p.Id, PhotoType = p.PhotoType.ToString(), p.TakenAt, p.UploadedAt }).ToListAsync(ct);
        // Other plates of the same house (BS-04 timeline across reissues).
        var siblings = await db.HousePlates.AsNoTracking().Where(p => p.HouseId == row.HouseId && p.Id != id).OrderByDescending(p => p.IssuedAt)
            .Select(p => new { p.Id, p.PlateNumber, Status = p.Status.ToString(), IssueType = p.IssueType.ToString(), p.IssuedAt }).ToListAsync(ct);
        return new { plate = row, events, photos = ph, siblings };
    }

    /// <summary>BS-01: cấp mới / cấp đổi / cấp lại. Đổi hoặc cấp lại: biển cũ còn hiệu lực tự chuyển Đã thu hồi.</summary>
    public async Task<object> IssueAsync(IssuePlateRequest r, CancellationToken ct = default)
    {
        if (!me.Has(Perms.PlateIssue)) throw new ForbiddenException();
        var h = await db.Houses.Include(x => x.Street).FirstOrDefaultAsync(x => x.Id == r.HouseId, ct) ?? throw new NotFoundException("Không tìm thấy hồ sơ");
        if (string.IsNullOrEmpty(h.CurrentNumber)) throw new BusinessException("PLATE_NO_NUMBER", "Nhà chưa có số chính thức, chưa thể cấp biển");
        var now = DateTime.UtcNow;
        var active = await db.HousePlates.Where(p => p.HouseId == h.Id && p.Status != PlateStatus.Revoked).ToListAsync(ct);
        if (r.IssueType == PlateIssueType.New && active.Count > 0)
            throw new BusinessException("PLATE_ACTIVE_EXISTS", $"Nhà đang có biển {active[0].PlateNumber} còn hiệu lực — chọn hình thức cấp đổi hoặc cấp lại", 409);
        if (r.IssueType != PlateIssueType.New && active.Count == 0 && !await db.HousePlates.AnyAsync(p => p.HouseId == h.Id, ct))
            throw new BusinessException("PLATE_NONE", "Nhà chưa từng được cấp biển — chọn hình thức cấp mới");
        var label = EnumLabels.Label(r.IssueType).ToLowerInvariant();
        foreach (var o in active) Transition(o, PlateStatus.Revoked, $"Thu hồi do {label}{(string.IsNullOrWhiteSpace(r.Note) ? "" : $": {r.Note}")}", now);
        var plate = new HousePlate
        {
            HouseId = h.Id, PlateNumber = $"{h.CurrentNumber}/{h.Street?.Code ?? "?"}", IssueType = r.IssueType, Status = PlateStatus.Issued, IssuedAt = now,
        };
        db.HousePlates.Add(plate);
        db.HousePlateEvents.Add(new HousePlateEvent { PlateId = plate.Id, ToStatus = PlateStatus.Issued, Note = $"Cấp biển ({label}){(string.IsNullOrWhiteSpace(r.Note) ? "" : $": {r.Note}")}", ByUserId = me.UserId, ByUserName = me.FullName, At = now });
        h.PlateStatus = PlateStatus.Issued;
        h.NeedsPlate = false;
        await db.SaveChangesAsync(ct);
        await notifier.BroadcastAsync("houses");
        return new { plate.Id, plate.PlateNumber, revoked = active.Select(a => a.PlateNumber) };
    }

    /// <summary>BS-02 / DD-08: Đã gắn | Chưa gắn được (bắt buộc lý do), kèm ảnh hiện trường và tọa độ.</summary>
    public async Task<object> InstallAsync(Guid id, InstallPlateInput r, Stream? photo, CancellationToken ct = default)
    {
        if (!me.Has(Perms.PlateConfirmInstall)) throw new ForbiddenException();
        var p = await db.HousePlates.FirstOrDefaultAsync(x => x.Id == id && db.Houses.Any(h => h.Id == x.HouseId), ct) ?? throw new NotFoundException("Không tìm thấy biển số");
        // Idempotent replay of the same offline submission.
        if (r.ClientId is { } cid && await db.HousePlateEvents.AnyAsync(e => e.Id == cid, ct)) return Result(p);
        if (!r.Installed && string.IsNullOrWhiteSpace(r.Reason)) throw new BusinessException("PLATE_REASON_REQUIRED", "Chưa gắn được biển: bắt buộc nhập lý do");
        if (p.Status == PlateStatus.Revoked) throw new BusinessException("PLATE_REVOKED", "Biển đã bị thu hồi, không thể xác nhận gắn", 409);
        if (p.Status == PlateStatus.Installed && r.Installed) return Result(p);

        var at = (r.At ?? DateTime.UtcNow).ToUniversalTime();
        if (photo is not null)
        {
            var ph = await photos.AddAsync(p.HouseId, PhotoType.Plate, photo, null, r.Lng, r.Lat, at, ct);
            p.PhotoIds = [.. p.PhotoIds, ph.Id];
        }
        if (r.Lng is { } lng && r.Lat is { } lat) p.Location = Application.Numbering.GeoMath.Pt(lng, lat);
        var to = r.Installed ? PlateStatus.Installed : PlateStatus.NotInstalled;
        Transition(p, to, r.Installed ? "Đã gắn biển" : $"Chưa gắn được: {r.Reason}", at, r.ClientId);
        if (r.Installed) { p.InstalledAt = at; p.InstalledBy = me.UserId; p.NotInstalledReason = null; }
        else p.NotInstalledReason = r.Reason!.Trim();
        if (r.TaskId is { } tid) p.InstallTaskId = tid;
        var h = await db.Houses.FirstAsync(x => x.Id == p.HouseId, ct);
        h.PlateStatus = to;
        // Install task: the house enters the task (for acceptance) and goes back to Pending.
        var taskId = r.TaskId ?? p.InstallTaskId;
        if (taskId is { } t)
        {
            var th = await db.FieldTaskHouses.FirstOrDefaultAsync(x => x.TaskId == t && x.HouseId == p.HouseId, ct);
            if (th is null) db.FieldTaskHouses.Add(new FieldTaskHouse { TaskId = t, HouseId = p.HouseId, AddedAt = DateTime.UtcNow });
            else { th.Result = TaskHouseResult.Pending; th.ReviewNote = null; th.ReviewedAt = null; }
            var task = await db.FieldTasks.FirstOrDefaultAsync(x => x.Id == t, ct);
            if (task is { Status: FieldTaskStatus.Assigned }) { task.Status = FieldTaskStatus.InProgress; task.StartedAt ??= DateTime.UtcNow; }
        }
        await db.SaveChangesAsync(ct);
        await notifier.BroadcastAsync("houses");
        return Result(p);
    }

    /// <summary>BS-03: thu hồi hoặc hủy biển (bắt buộc lý do).</summary>
    public async Task<object> RevokeAsync(Guid id, RevokePlateRequest r, CancellationToken ct = default)
    {
        if (!me.Has(Perms.PlateRevoke)) throw new ForbiddenException();
        if (string.IsNullOrWhiteSpace(r.Reason)) throw new BusinessException("REASON_REQUIRED", "Bắt buộc nhập lý do");
        var p = await db.HousePlates.FirstOrDefaultAsync(x => x.Id == id && db.Houses.Any(h => h.Id == x.HouseId), ct) ?? throw new NotFoundException("Không tìm thấy biển số");
        if (p.Status == PlateStatus.Revoked) throw new BusinessException("PLATE_REVOKED", "Biển đã được thu hồi trước đó", 409);
        var now = DateTime.UtcNow;
        Transition(p, PlateStatus.Revoked, $"{(r.Cancel ? "Hủy biển" : "Thu hồi")}: {r.Reason.Trim()}", now);
        p.RevokeReason = (r.Cancel ? "Hủy: " : "") + r.Reason.Trim();
        var h = await db.Houses.FirstAsync(x => x.Id == p.HouseId, ct);
        var otherActive = await db.HousePlates.Where(x => x.HouseId == h.Id && x.Id != p.Id && x.Status != PlateStatus.Revoked)
            .OrderByDescending(x => x.IssuedAt).Select(x => (PlateStatus?)x.Status).FirstOrDefaultAsync(ct);
        h.PlateStatus = otherActive ?? PlateStatus.Revoked;
        await db.SaveChangesAsync(ct);
        await notifier.BroadcastAsync("houses");
        return Result(p);
    }

    /// <summary>Install acceptance asked for a redo (TC): plate goes back to Đã cấp.</summary>
    public void ResetForRedo(HousePlate p, string reason)
    {
        if (p.Status is PlateStatus.Installed or PlateStatus.NotInstalled)
        {
            Transition(p, PlateStatus.Issued, $"Yêu cầu thi công lại: {reason}", DateTime.UtcNow);
            p.InstalledAt = null;
        }
    }

    private void Transition(HousePlate p, PlateStatus to, string note, DateTime at, Guid? eventId = null)
    {
        db.HousePlateEvents.Add(new HousePlateEvent { Id = eventId ?? Guid.CreateVersion7(), PlateId = p.Id, FromStatus = p.Status, ToStatus = to, Note = note, ByUserId = me.UserId, ByUserName = me.FullName, At = at });
        p.Status = to;
        if (to == PlateStatus.Revoked) p.RevokedAt = at;
    }

    private static object Result(HousePlate p) => new { p.Id, p.PlateNumber, Status = p.Status.ToString(), p.InstalledAt, p.NotInstalledReason, p.RevokedAt };
}

public record PlateRow(Guid Id, string PlateNumber, string IssueType, string Status, DateTime IssuedAt, DateTime? InstalledAt, string? NotInstalledReason,
    DateTime? RevokedAt, string? RevokeReason, Guid HouseId, string HouseCode, string? CurrentNumber, string? Street, string? Hamlet, string? OwnerName,
    string? NewAddress, double? Lng, double? Lat, double? InstallLng, double? InstallLat, int PhotoCount, Guid? InstallTaskId);
