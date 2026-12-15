using BlueAddress.Application.Common;
using BlueAddress.Application.Numbering;
using BlueAddress.Application.Settings;
using BlueAddress.Domain;
using BlueAddress.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace BlueAddress.Infrastructure.Services;

public record CampaignInput(CampaignType Type, string Name, DateOnly StartDate, DateOnly EndDate, CampaignStatus? Status, int PlannedHouseCount);
public record ZoneInput(string Name, string? Color, List<double[]>? Polygon, List<Guid>? StreetIds);
public record DailyPlanInput(DateOnly Date, Guid? UserId, Guid? HamletId, int PlannedCount);
public record TaskInput(Guid CampaignId, Guid? ZoneId, Guid AssigneeUserId, int QuotaHouses, DateOnly? DueDate, string? Notes);
public record TaskQuery(Guid? CampaignId, CampaignType? Type, string? Status, Guid? AssigneeId, bool Mine = false);
public record ReviewItem(Guid HouseId, TaskHouseResult Result, string? Note);
public record ReviewInput(List<ReviewItem> Items);
public record ReasonInput(string? Reason);
public record FieldStatsQuery(CampaignType Type = CampaignType.Survey, DateOnly? From = null, DateOnly? To = null, Guid? HamletId = null, Guid? UserId = null, Guid? CampaignId = null, bool Mine = false);

public record DayPoint(DateOnly Date, int Actual, int Planned, double Ma7);
public record GroupRow(Guid? Id, string Name, int Actual, int Planned, int Passed, int Resurvey);
public record DetailRow(string HouseCode, string? Number, string? Street, string? Hamlet, string? Owner, string? Address, DateTime At, string? By, string? Result, string? Note, double? AccuracyM);
public record FieldStats(List<DayPoint> Days, List<GroupRow> ByHamlet, List<GroupRow> ByUser, int Total, int Planned, int Passed, int Resurvey, DateOnly From, DateOnly To);

/// <summary>KS-01..05 khảo sát và TC-01..03 thi công: đợt, phân vùng, nhiệm vụ, dòng thời gian, nghiệm thu, thống kê.</summary>
public class FieldService(AppDbContext db, ICurrentUser me, INotifier notifier, ISettingsService settings, PlateService plates)
{
    private static string ManagePerm(CampaignType t) => t == CampaignType.Survey ? Perms.SurveyCampaignManage : Perms.InstallCampaignManage;
    private static string AssignPerm(CampaignType t) => t == CampaignType.Survey ? Perms.SurveyTaskAssign : Perms.InstallCampaignManage;
    private static string AcceptPerm(CampaignType t) => t == CampaignType.Survey ? Perms.SurveyAccept : Perms.InstallAccept;
    private static string ExecutePerm(CampaignType t) => t == CampaignType.Survey ? Perms.SurveyTaskExecute : Perms.InstallTaskExecute;
    private void Require(string perm) { if (!me.Has(perm)) throw new ForbiddenException(); }

    // ======================= Campaigns (KS-01) =======================

    public async Task<object> ListCampaignsAsync(CampaignType? type, CancellationToken ct = default)
    {
        var q = db.Campaigns.AsNoTracking().AsQueryable();
        if (type is { } t) q = q.Where(c => c.Type == t);
        var list = await q.OrderByDescending(c => c.StartDate).ThenByDescending(c => c.CreatedAt).ToListAsync(ct);
        var ids = list.Select(c => c.Id).ToList();
        var taskStats = await db.FieldTasks.AsNoTracking().Where(t => ids.Contains(t.CampaignId))
            .GroupBy(t => t.CampaignId).Select(g => new { g.Key, Tasks = g.Count(), Quota = g.Sum(t => t.QuotaHouses), Done = g.Count(t => t.Status == FieldTaskStatus.Completed) }).ToListAsync(ct);
        var houses = await db.FieldTaskHouses.AsNoTracking().Where(th => db.FieldTasks.Any(t => t.Id == th.TaskId && ids.Contains(t.CampaignId)))
            .GroupBy(th => db.FieldTasks.Where(t => t.Id == th.TaskId).Select(t => t.CampaignId).First())
            .Select(g => new { g.Key, Count = g.Count(), Passed = g.Count(x => x.Result == TaskHouseResult.Passed) }).ToListAsync(ct);
        return list.Select(c =>
        {
            var ts = taskStats.FirstOrDefault(x => x.Key == c.Id);
            var hs = houses.FirstOrDefault(x => x.Key == c.Id);
            return new
            {
                c.Id, Type = c.Type.ToString(), c.Name, c.StartDate, c.EndDate, Status = c.Status.ToString(), c.PlannedHouseCount,
                Tasks = ts?.Tasks ?? 0, Quota = ts?.Quota ?? 0, CompletedTasks = ts?.Done ?? 0, Houses = hs?.Count ?? 0, Passed = hs?.Passed ?? 0,
            };
        });
    }

    public async Task<object> GetCampaignAsync(Guid id, CancellationToken ct = default)
    {
        var c = await db.Campaigns.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Không tìm thấy đợt");
        var zones = await db.Zones.AsNoTracking().Include(z => z.Streets).Where(z => z.CampaignId == id && !z.IsDeleted).OrderBy(z => z.Name).ToListAsync(ct);
        var streetIds = zones.SelectMany(z => z.Streets.Select(s => s.StreetId)).Distinct().ToList();
        var streetNames = await db.Streets.AsNoTracking().Where(s => streetIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var tasks = await TaskRowsAsync(db.FieldTasks.AsNoTracking().Where(t => t.CampaignId == id), ct);
        var plans = await db.DailyPlans.AsNoTracking().Where(p => p.CampaignId == id).OrderBy(p => p.Date)
            .Select(p => new { p.Id, p.Date, p.UserId, p.HamletId, p.PlannedCount }).ToListAsync(ct);
        return new
        {
            c.Id, Type = c.Type.ToString(), c.Name, c.StartDate, c.EndDate, Status = c.Status.ToString(), c.PlannedHouseCount, c.CommuneId,
            Zones = zones.Select(z => new
            {
                z.Id, z.Name, z.Color,
                Polygon = z.Geometry?.ExteriorRing.Coordinates.Select(p => new[] { Math.Round(p.X, 7), Math.Round(p.Y, 7) }),
                Streets = z.Streets.Select(s => new { Id = s.StreetId, Name = streetNames.GetValueOrDefault(s.StreetId) ?? "" }),
                Tasks = tasks.Count(t => t.ZoneId == z.Id),
            }),
            Tasks = tasks,
            DailyPlans = plans,
        };
    }

    public async Task<object> SaveCampaignAsync(Guid? id, CampaignInput i, CancellationToken ct = default)
    {
        Require(ManagePerm(i.Type));
        if (string.IsNullOrWhiteSpace(i.Name)) throw new BusinessException("NAME_REQUIRED", "Nhập tên đợt");
        if (i.EndDate < i.StartDate) throw new BusinessException("DATE_RANGE", "Ngày kết thúc phải sau ngày bắt đầu");
        Campaign c;
        if (id is null)
        {
            var commune = me.CommuneId ?? await db.AdminUnits.Where(a => a.Level == AdminLevel.Commune).OrderBy(a => a.Code).Select(a => a.Id).FirstAsync(ct);
            c = new Campaign { Type = i.Type, CommuneId = commune };
            db.Campaigns.Add(c);
        }
        else
        {
            c = await db.Campaigns.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Không tìm thấy đợt");
            if (c.Type != i.Type) throw new BusinessException("TYPE_LOCKED", "Không đổi được loại đợt");
        }
        c.Name = i.Name.Trim(); c.StartDate = i.StartDate; c.EndDate = i.EndDate; c.PlannedHouseCount = Math.Max(0, i.PlannedHouseCount);
        if (i.Status is { } st) c.Status = st;
        await db.SaveChangesAsync(ct);
        return new { c.Id };
    }

    public async Task DeleteCampaignAsync(Guid id, CancellationToken ct = default)
    {
        var c = await db.Campaigns.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        Require(ManagePerm(c.Type));
        if (await db.FieldTasks.AnyAsync(t => t.CampaignId == id && t.Status != FieldTaskStatus.Assigned, ct))
            throw new BusinessException("CAMPAIGN_IN_USE", "Đợt đã có nhiệm vụ đang thực hiện — chuyển trạng thái Kết thúc thay vì xóa", 409);
        db.Campaigns.Remove(c);
        foreach (var t in await db.FieldTasks.Where(t => t.CampaignId == id).ToListAsync(ct)) db.FieldTasks.Remove(t);
        await db.SaveChangesAsync(ct);
    }

    // ---------- Zones ----------

    private static Polygon? ToPolygon(List<double[]>? pts)
    {
        if (pts is null || pts.Count < 3) return null;
        var coords = pts.Select(p => new Coordinate(Math.Round(p[0], 7), Math.Round(p[1], 7))).ToList();
        if (!coords[0].Equals2D(coords[^1])) coords.Add(coords[0].Copy());
        var poly = GeoMath.Factory.CreatePolygon(coords.ToArray());
        if (!poly.IsValid) poly = (Polygon)NetTopologySuite.Geometries.Utilities.GeometryFixer.Fix(poly).GetGeometryN(0);
        return poly;
    }

    public async Task<object> SaveZoneAsync(Guid campaignId, Guid? zoneId, ZoneInput i, CancellationToken ct = default)
    {
        var c = await db.Campaigns.FirstOrDefaultAsync(x => x.Id == campaignId, ct) ?? throw new NotFoundException("Không tìm thấy đợt");
        Require(ManagePerm(c.Type));
        if (string.IsNullOrWhiteSpace(i.Name)) throw new BusinessException("NAME_REQUIRED", "Nhập tên phân vùng");
        Zone z;
        if (zoneId is null) { z = new Zone { CampaignId = c.Id }; db.Zones.Add(z); }
        else z = await db.Zones.Include(x => x.Streets).FirstOrDefaultAsync(x => x.Id == zoneId && x.CampaignId == campaignId, ct) ?? throw new NotFoundException("Không tìm thấy phân vùng");
        z.Name = i.Name.Trim();
        if (!string.IsNullOrWhiteSpace(i.Color)) z.Color = i.Color;
        if (i.Polygon is not null) z.Geometry = ToPolygon(i.Polygon);
        if (i.StreetIds is not null)
        {
            var valid = await db.Streets.Where(s => i.StreetIds.Contains(s.Id)).Select(s => s.Id).ToListAsync(ct);
            z.Streets.RemoveAll(s => !valid.Contains(s.StreetId));
            foreach (var sid in valid.Where(v => z.Streets.All(s => s.StreetId != v))) z.Streets.Add(new ZoneStreet { ZoneId = z.Id, StreetId = sid });
        }
        await db.SaveChangesAsync(ct);
        return new { z.Id };
    }

    public async Task DeleteZoneAsync(Guid campaignId, Guid zoneId, CancellationToken ct = default)
    {
        var c = await db.Campaigns.FirstOrDefaultAsync(x => x.Id == campaignId, ct) ?? throw new NotFoundException();
        Require(ManagePerm(c.Type));
        var z = await db.Zones.FirstOrDefaultAsync(x => x.Id == zoneId && x.CampaignId == campaignId, ct) ?? throw new NotFoundException();
        if (await db.FieldTasks.AnyAsync(t => t.ZoneId == zoneId, ct)) throw new BusinessException("ZONE_IN_USE", "Phân vùng đã được giao nhiệm vụ", 409);
        db.Zones.Remove(z);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>KS-01: tuyến cắt qua khoanh vùng (gợi ý gán tuyến vào phân vùng).</summary>
    public async Task<object> StreetsInPolygonAsync(List<double[]> polygon, CancellationToken ct = default)
    {
        var poly = ToPolygon(polygon) ?? throw new BusinessException("POLYGON_INVALID", "Vùng vẽ không hợp lệ");
        var streets = await db.Streets.AsNoTracking().Where(s => s.Geometry != null).Select(s => new { s.Id, s.Name, s.Geometry }).ToListAsync(ct);
        return streets.Where(s => poly.Intersects(s.Geometry)).Select(s => new { s.Id, s.Name }).OrderBy(s => s.Name);
    }

    public async Task SaveDailyPlansAsync(Guid campaignId, List<DailyPlanInput> plans, CancellationToken ct = default)
    {
        var c = await db.Campaigns.FirstOrDefaultAsync(x => x.Id == campaignId, ct) ?? throw new NotFoundException();
        Require(ManagePerm(c.Type));
        db.DailyPlans.RemoveRange(await db.DailyPlans.Where(p => p.CampaignId == campaignId).ToListAsync(ct));
        foreach (var p in plans.Where(p => p.PlannedCount > 0))
            db.DailyPlans.Add(new DailyPlan { CampaignId = campaignId, Date = p.Date, UserId = p.UserId, HamletId = p.HamletId, PlannedCount = p.PlannedCount });
        await db.SaveChangesAsync(ct);
    }

    // ======================= Tasks (KS-02, KS-03) =======================

    public record TaskRow(Guid Id, Guid CampaignId, string Campaign, string Type, Guid? ZoneId, string? Zone, Guid AssigneeUserId, string? Assignee,
        int QuotaHouses, DateOnly? DueDate, string? Notes, string Status, DateTime CreatedAt, DateTime? StartedAt, DateTime? SubmittedAt, DateTime? CompletedAt,
        int Done, int Passed, int Resurvey, int Pending, bool Overdue);

    private async Task<List<TaskRow>> TaskRowsAsync(IQueryable<FieldTask> q, CancellationToken ct)
    {
        var rows = await q.OrderByDescending(t => t.CreatedAt).Select(t => new
        {
            t.Id, t.CampaignId, Campaign = t.Campaign!.Name, t.Campaign.Type, t.ZoneId, Zone = t.Zone != null ? t.Zone.Name : null, t.AssigneeUserId,
            t.QuotaHouses, t.DueDate, t.Notes, t.Status, t.CreatedAt, t.StartedAt, t.SubmittedAt, t.CompletedAt,
        }).ToListAsync(ct);
        var ids = rows.Select(r => r.Id).ToList();
        // Assignee names looked up without scope filters (a hamlet officer may sit outside the viewer's QT-06 scope).
        var userIds = rows.Select(r => r.AssigneeUserId).Distinct().ToList();
        var names = await db.Users.IgnoreQueryFilters().AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var counts = await db.FieldTaskHouses.AsNoTracking().Where(h => ids.Contains(h.TaskId)).GroupBy(h => h.TaskId)
            .Select(g => new { g.Key, Total = g.Count(), Passed = g.Count(x => x.Result == TaskHouseResult.Passed), Resurvey = g.Count(x => x.Result == TaskHouseResult.Resurvey) }).ToListAsync(ct);
        // Install tasks: "done" = the active plate was confirmed (installed / not installed) after the house joined the task;
        // a "not installed" result from an earlier campaign does not count.
        var installDone = await db.FieldTaskHouses.AsNoTracking().Where(h => ids.Contains(h.TaskId)
                && db.HousePlates.Any(p => p.HouseId == h.HouseId && (p.Status == PlateStatus.Installed || p.Status == PlateStatus.NotInstalled)
                    && db.HousePlateEvents.Any(e => e.PlateId == p.Id && e.ToStatus == p.Status && e.At >= h.AddedAt)))
            .GroupBy(h => h.TaskId).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        return rows.Select(r =>
        {
            var c = counts.FirstOrDefault(x => x.Key == r.Id);
            var done = r.Type == CampaignType.Install ? installDone.FirstOrDefault(x => x.Key == r.Id)?.Count ?? 0 : c?.Total ?? 0;
            return new TaskRow(r.Id, r.CampaignId, r.Campaign, r.Type.ToString(), r.ZoneId, r.Zone, r.AssigneeUserId, names.GetValueOrDefault(r.AssigneeUserId), r.QuotaHouses, r.DueDate, r.Notes,
                r.Status.ToString(), r.CreatedAt, r.StartedAt, r.SubmittedAt, r.CompletedAt, done, c?.Passed ?? 0, c?.Resurvey ?? 0,
                (c?.Total ?? 0) - (c?.Passed ?? 0) - (c?.Resurvey ?? 0),
                r.DueDate is { } d && d < today && r.Status is not (FieldTaskStatus.Completed or FieldTaskStatus.Submitted));
        }).ToList();
    }

    public async Task<List<TaskRow>> ListTasksAsync(TaskQuery q, CancellationToken ct = default)
    {
        var t = db.FieldTasks.AsNoTracking().AsQueryable();
        if (q.CampaignId is { } cid) t = t.Where(x => x.CampaignId == cid);
        if (q.Type is { } ty) t = t.Where(x => x.Campaign!.Type == ty);
        if (q.AssigneeId is { } aid) t = t.Where(x => x.AssigneeUserId == aid);
        if (q.Mine || (!me.Has(Perms.SurveyAccept) && !me.Has(Perms.InstallAccept) && !me.Has(Perms.SurveyTaskAssign) && !me.Has(Perms.InstallCampaignManage)))
            t = t.Where(x => x.AssigneeUserId == me.UserId);
        if (!string.IsNullOrWhiteSpace(q.Status))
        {
            var sts = q.Status.Split(',').Select(s => Enum.TryParse<FieldTaskStatus>(s, true, out var v) ? v : (FieldTaskStatus?)null).Where(v => v is not null).Select(v => v!.Value).ToList();
            t = t.Where(x => sts.Contains(x.Status));
        }
        return await TaskRowsAsync(t, ct);
    }

    private async Task<(FieldTask task, CampaignType type)> LoadTaskAsync(Guid id, CancellationToken ct)
    {
        var t = await db.FieldTasks.Include(x => x.Campaign).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Không tìm thấy nhiệm vụ");
        return (t, t.Campaign!.Type);
    }

    public async Task<object> GetTaskAsync(Guid id, CancellationToken ct = default)
    {
        var (t, type) = await LoadTaskAsync(id, ct);
        var isMine = t.AssigneeUserId == me.UserId;
        if (!isMine && !me.Has(AcceptPerm(type)) && !me.Has(AssignPerm(type)) && !me.Has(ManagePerm(type))) throw new ForbiddenException();
        var row = (await TaskRowsAsync(db.FieldTasks.AsNoTracking().Where(x => x.Id == id), ct)).Single();
        var events = await db.FieldTaskEvents.AsNoTracking().Where(e => e.TaskId == id).OrderBy(e => e.At)
            .Select(e => new { e.Id, e.EventType, e.Message, e.ByUserName, e.At }).ToListAsync(ct);
        var zone = t.ZoneId is { } zid ? await db.Zones.AsNoTracking().Include(z => z.Streets).FirstOrDefaultAsync(z => z.Id == zid, ct) : null;
        var houses = await TaskHousesAsync(t, type, zone, ct);
        return new
        {
            task = row, events, houses,
            zone = zone is null ? null : new
            {
                zone.Id, zone.Name, zone.Color, Polygon = zone.Geometry?.ExteriorRing.Coordinates.Select(p => new[] { Math.Round(p.X, 7), Math.Round(p.Y, 7) }),
                StreetIds = zone.Streets.Select(s => s.StreetId),
            },
            can = new
            {
                start = isMine && t.Status is FieldTaskStatus.Assigned or FieldTaskStatus.Redo,
                submit = isMine && t.Status is FieldTaskStatus.InProgress or FieldTaskStatus.Redo,
                review = me.Has(AcceptPerm(type)) && t.Status is FieldTaskStatus.Submitted or FieldTaskStatus.InProgress or FieldTaskStatus.Redo,
                manage = me.Has(AssignPerm(type)),
            },
        };
    }

    /// <summary>Task houses with QC flags (KS-04): thiếu ảnh bắt buộc, GPS kém hơn ngưỡng, vị trí ngoài phân vùng.</summary>
    private async Task<List<object>> TaskHousesAsync(FieldTask t, CampaignType type, Zone? zone, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var rows = await db.FieldTaskHouses.AsNoTracking().Where(x => x.TaskId == t.Id).Select(x => new
        {
            x.HouseId, x.Result, x.ReviewNote, x.AddedAt, x.ReviewedAt, h = x.House!, Street = x.House!.Street != null ? x.House.Street.Name : x.House.RawStreetName,
            Hamlet = x.House.Hamlet != null ? x.House.Hamlet.Name : null,
            PhotoTypes = db.HousePhotos.Where(p => p.HouseId == x.HouseId).Select(p => p.PhotoType).ToList(),
            PhotoCount = db.HousePhotos.Count(p => p.HouseId == x.HouseId),
            Plate = db.HousePlates.Where(p => p.HouseId == x.HouseId && p.Status != PlateStatus.Revoked).OrderByDescending(p => p.IssuedAt)
                .Select(p => new { p.Id, p.PlateNumber, Status = p.Status.ToString(), p.NotInstalledReason, p.InstalledAt, Photos = p.PhotoIds.Count }).FirstOrDefault(),
        }).ToListAsync(ct);
        return rows.Select(r =>
        {
            var issues = new List<string>();
            if (type == CampaignType.Survey)
            {
                var missing = s.RequiredPhotoTypes.Where(pt => !r.PhotoTypes.Contains(pt)).ToList();
                if (missing.Count > 0) issues.Add("Thiếu ảnh: " + string.Join(", ", missing.Select(m => EnumLabels.Label(m).ToLowerInvariant())));
                if (r.h.LocationAccuracyM is { } acc && acc > s.GpsAccuracyThresholdM) issues.Add($"GPS sai số {acc:0} m (> {s.GpsAccuracyThresholdM} m)");
            }
            else if (r.Plate is { Status: "Installed", Photos: 0 }) issues.Add("Thiếu ảnh hiện trường gắn biển");
            if (r.h.Location is null) issues.Add("Chưa có tọa độ");
            else if (zone?.Geometry is { } g && !g.Covers(r.h.Location)) issues.Add("Vị trí ngoài phân vùng");
            return (object)new
            {
                r.HouseId, Result = r.Result.ToString(), r.ReviewNote, r.AddedAt, r.ReviewedAt, r.h.HouseCode, r.h.CurrentNumber, r.Street, r.Hamlet, r.h.OwnerName,
                r.h.NewAddress, Lng = r.h.Location?.X, Lat = r.h.Location?.Y, r.h.LocationAccuracyM, r.h.CreatedAt, r.h.NeedsResurvey, r.PhotoCount, r.Plate, Issues = issues,
            };
        }).ToList();
    }

    private void Event(Guid taskId, string type, string message) =>
        db.FieldTaskEvents.Add(new FieldTaskEvent { TaskId = taskId, EventType = type, Message = message, ByUserId = me.UserId, ByUserName = me.FullName, At = DateTime.UtcNow });

    public async Task<object> CreateTaskAsync(TaskInput i, CancellationToken ct = default)
    {
        var c = await db.Campaigns.FirstOrDefaultAsync(x => x.Id == i.CampaignId, ct) ?? throw new NotFoundException("Không tìm thấy đợt");
        Require(AssignPerm(c.Type));
        if (c.Status == CampaignStatus.Closed) throw new BusinessException("CAMPAIGN_CLOSED", "Đợt đã kết thúc", 409);
        var user = await db.Users.AsNoTracking().Include(u => u.UserRoles).ThenInclude(ur => ur.Role).ThenInclude(r => r!.RolePermissions)
            .FirstOrDefaultAsync(u => u.Id == i.AssigneeUserId && !u.IsLocked, ct) ?? throw new BusinessException("USER_INVALID", "Cán bộ không tồn tại hoặc đã bị khóa");
        var perm = ExecutePerm(c.Type);
        if (!user.UserRoles.Any(ur => ur.Role!.RolePermissions.Any(rp => rp.PermissionCode == perm)))
            throw new BusinessException("USER_NOT_FIELD", $"{user.FullName} không có quyền {(c.Type == CampaignType.Survey ? "thực hiện khảo sát" : "thực hiện gắn biển")}");
        Zone? zone = null;
        if (i.ZoneId is { } zid) zone = await db.Zones.Include(z => z.Streets).FirstOrDefaultAsync(z => z.Id == zid && z.CampaignId == c.Id, ct) ?? throw new NotFoundException("Không tìm thấy phân vùng");
        var t = new FieldTask { CampaignId = c.Id, ZoneId = zone?.Id, AssigneeUserId = user.Id, QuotaHouses = Math.Max(0, i.QuotaHouses), DueDate = i.DueDate, Notes = i.Notes?.Trim() };
        db.FieldTasks.Add(t);
        var added = 0;
        if (c.Type == CampaignType.Install && zone is not null)
        {
            // TC: plates waiting to be installed inside the zone (by assigned streets or polygon).
            var sids = zone.Streets.Select(s => s.StreetId).ToList();
            var geom = zone.Geometry;
            var houseIds = await db.HousePlates.Where(p => p.Status == PlateStatus.Issued || p.Status == PlateStatus.NotInstalled)
                .Where(p => db.Houses.Any(h => h.Id == p.HouseId && ((h.StreetId != null && sids.Contains(h.StreetId.Value)) || (geom != null && h.Location != null && geom.Covers(h.Location)))))
                .Select(p => p.HouseId).Distinct().ToListAsync(ct);
            var busy = await db.FieldTaskHouses.Where(th => houseIds.Contains(th.HouseId) && db.FieldTasks.Any(ft => ft.Id == th.TaskId && ft.Status != FieldTaskStatus.Completed && !ft.IsDeleted))
                .Select(th => th.HouseId).ToListAsync(ct);
            foreach (var hid in houseIds.Except(busy)) db.FieldTaskHouses.Add(new FieldTaskHouse { TaskId = t.Id, HouseId = hid, AddedAt = DateTime.UtcNow });
            added = houseIds.Count - busy.Count;
            if (t.QuotaHouses == 0) t.QuotaHouses = added;
        }
        Event(t.Id, "Assigned", $"Giao cho {user.FullName}: chỉ tiêu {t.QuotaHouses} nhà{(zone is null ? "" : $", phân vùng {zone.Name}")}{(t.DueDate is { } d ? $", hạn {d:dd/MM/yyyy}" : "")}{(added > 0 ? $"; {added} biển cần gắn" : "")}");
        await db.SaveChangesAsync(ct);
        await notifier.NotifyAsync([user.Id], c.Type == CampaignType.Survey ? "Nhiệm vụ khảo sát mới" : "Nhiệm vụ gắn biển mới",
            $"{c.Name}{(zone is null ? "" : $" – {zone.Name}")}: chỉ tiêu {t.QuotaHouses} nhà{(t.DueDate is { } dd ? $", hạn {dd:dd/MM/yyyy}" : "")}", $"/tasks/{t.Id}", "task", ct);
        return new { t.Id, houses = added };
    }

    public async Task UpdateTaskAsync(Guid id, TaskInput i, CancellationToken ct = default)
    {
        var (t, type) = await LoadTaskAsync(id, ct);
        Require(AssignPerm(type));
        var changes = new List<string>();
        if (t.AssigneeUserId != i.AssigneeUserId)
        {
            var u = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == i.AssigneeUserId && !x.IsLocked, ct) ?? throw new BusinessException("USER_INVALID", "Cán bộ không hợp lệ");
            changes.Add($"chuyển giao cho {u.FullName}");
            t.AssigneeUserId = u.Id;
            await notifier.NotifyAsync([u.Id], "Bạn được giao nhiệm vụ", t.Campaign!.Name, $"/tasks/{t.Id}", "task", ct);
        }
        if (t.QuotaHouses != i.QuotaHouses) { changes.Add($"chỉ tiêu {t.QuotaHouses} → {i.QuotaHouses}"); t.QuotaHouses = Math.Max(0, i.QuotaHouses); }
        if (t.DueDate != i.DueDate) { changes.Add($"hạn {i.DueDate:dd/MM/yyyy}"); t.DueDate = i.DueDate; }
        t.Notes = i.Notes?.Trim();
        if (changes.Count > 0) Event(t.Id, "Updated", "Cập nhật: " + string.Join(", ", changes));
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteTaskAsync(Guid id, CancellationToken ct = default)
    {
        var (t, type) = await LoadTaskAsync(id, ct);
        Require(AssignPerm(type));
        if (t.Status != FieldTaskStatus.Assigned || await db.FieldTaskHouses.AnyAsync(h => h.TaskId == id && type == CampaignType.Survey, ct))
            throw new BusinessException("TASK_STARTED", "Nhiệm vụ đã bắt đầu, không xóa được", 409);
        db.FieldTaskHouses.RemoveRange(await db.FieldTaskHouses.Where(h => h.TaskId == id).ToListAsync(ct));
        db.FieldTasks.Remove(t);
        await db.SaveChangesAsync(ct);
    }

    private FieldTask Mine(FieldTask t) => t.AssigneeUserId == me.UserId ? t : throw new ForbiddenException("Nhiệm vụ không được giao cho bạn");

    /// <summary>DD-04 Bắt đầu.</summary>
    public async Task StartAsync(Guid id, CancellationToken ct = default)
    {
        var (t, _) = await LoadTaskAsync(id, ct);
        Mine(t);
        if (t.Status is FieldTaskStatus.InProgress) return; // idempotent (offline replay)
        if (t.Status is not (FieldTaskStatus.Assigned or FieldTaskStatus.Redo)) throw new BusinessException("TASK_STATE", "Nhiệm vụ không ở trạng thái chờ bắt đầu", 409);
        t.Status = FieldTaskStatus.InProgress;
        t.StartedAt ??= DateTime.UtcNow;
        Event(t.Id, "Started", "Bắt đầu thực hiện");
        await db.SaveChangesAsync(ct);
    }

    /// <summary>DD-04 Gửi kết quả → chờ nghiệm thu.</summary>
    public async Task SubmitAsync(Guid id, ReasonInput r, CancellationToken ct = default)
    {
        var (t, type) = await LoadTaskAsync(id, ct);
        Mine(t);
        if (t.Status == FieldTaskStatus.Submitted) return;
        if (t.Status is not (FieldTaskStatus.InProgress or FieldTaskStatus.Redo or FieldTaskStatus.Assigned)) throw new BusinessException("TASK_STATE", "Nhiệm vụ không ở trạng thái đang thực hiện", 409);
        var count = await db.FieldTaskHouses.CountAsync(h => h.TaskId == id, ct);
        if (count == 0) throw new BusinessException("TASK_EMPTY", "Chưa có nhà nào trong nhiệm vụ để gửi nghiệm thu");
        t.Status = FieldTaskStatus.Submitted;
        t.StartedAt ??= DateTime.UtcNow;
        t.SubmittedAt = DateTime.UtcNow;
        Event(t.Id, "Submitted", $"Gửi kết quả: {count} nhà{(string.IsNullOrWhiteSpace(r.Reason) ? "" : $". {r.Reason.Trim()}")}");
        await db.SaveChangesAsync(ct);
        var reviewers = await UsersWithAsync(AcceptPerm(type), ct);
        await notifier.NotifyAsync(reviewers.Where(u => u != me.UserId), "Nhiệm vụ chờ nghiệm thu", $"{me.FullName} gửi kết quả {t.Campaign!.Name} ({count} nhà)", $"/tasks/{t.Id}", "task", ct);
    }

    /// <summary>DD-04 Báo cáo vấn đề tại hiện trường.</summary>
    public async Task ReportIssueAsync(Guid id, ReasonInput r, CancellationToken ct = default)
    {
        var (t, type) = await LoadTaskAsync(id, ct);
        Mine(t);
        if (string.IsNullOrWhiteSpace(r.Reason)) throw new BusinessException("REASON_REQUIRED", "Nhập nội dung vấn đề");
        Event(t.Id, "Issue", "Báo cáo vấn đề: " + r.Reason.Trim());
        await db.SaveChangesAsync(ct);
        var to = new List<Guid>();
        if (t.CreatedBy is { } cb) to.Add(cb);
        to.AddRange(await UsersWithAsync(AssignPerm(type), ct));
        await notifier.NotifyAsync(to.Where(u => u != me.UserId), "Báo cáo vấn đề từ hiện trường", $"{me.FullName}: {r.Reason.Trim()}", $"/tasks/{t.Id}", "warning", ct);
    }

    /// <summary>KS-04 / TC: nghiệm thu từng nhà hoặc hàng loạt. Khảo sát lại / thi công lại bắt buộc lý do.</summary>
    public async Task<object> ReviewAsync(Guid id, ReviewInput input, CancellationToken ct = default)
    {
        var (t, type) = await LoadTaskAsync(id, ct);
        Require(AcceptPerm(type));
        if (input.Items.Count == 0) throw new BusinessException("EMPTY", "Chưa chọn nhà");
        if (input.Items.Any(i => i.Result == TaskHouseResult.Resurvey && string.IsNullOrWhiteSpace(i.Note)))
            throw new BusinessException("REASON_REQUIRED", type == CampaignType.Survey ? "Khảo sát lại: bắt buộc nhập lý do" : "Thi công lại: bắt buộc nhập lý do");
        var ids = input.Items.Select(i => i.HouseId).ToList();
        var ths = await db.FieldTaskHouses.Where(x => x.TaskId == id && ids.Contains(x.HouseId)).ToListAsync(ct);
        var houses = await db.Houses.Where(h => ids.Contains(h.Id)).ToDictionaryAsync(h => h.Id, ct);
        var now = DateTime.UtcNow;
        int passed = 0, redo = 0;
        foreach (var it in input.Items)
        {
            var th = ths.FirstOrDefault(x => x.HouseId == it.HouseId);
            if (th is null || !houses.TryGetValue(it.HouseId, out var h)) continue;
            th.Result = it.Result; th.ReviewNote = it.Note?.Trim(); th.ReviewedAt = now;
            if (it.Result == TaskHouseResult.Passed) passed++;
            if (it.Result == TaskHouseResult.Resurvey)
            {
                redo++;
                if (type == CampaignType.Survey)
                {
                    h.NeedsResurvey = true; h.ResurveyReason = it.Note!.Trim(); h.ResurveyMarkedAt = now; h.ResurveyMarkedBy = me.UserId;
                }
                else
                {
                    var p = await db.HousePlates.Where(x => x.HouseId == h.Id && x.Status != PlateStatus.Revoked).OrderByDescending(x => x.IssuedAt).FirstOrDefaultAsync(ct);
                    if (p is not null) { plates.ResetForRedo(p, it.Note!.Trim()); h.PlateStatus = p.Status; }
                }
            }
        }
        var label = type == CampaignType.Survey ? "khảo sát lại" : "thi công lại";
        Event(t.Id, "Reviewed", $"Nghiệm thu: {passed} đạt, {redo} {label}");
        if (redo > 0 && t.Status != FieldTaskStatus.Completed) t.Status = FieldTaskStatus.Redo;
        await db.SaveChangesAsync(ct);
        if (redo > 0)
            await notifier.NotifyAsync([t.AssigneeUserId], $"Có {redo} nhà cần {label}", $"{t.Campaign!.Name}: xem lý do trong nhiệm vụ", $"/tasks/{t.Id}", "warning", ct);
        await notifier.BroadcastAsync("houses");
        return new { passed, redo };
    }

    /// <summary>KS-03: Hoàn thành (mọi nhà đã đạt) hoặc Cần làm lại (bắt buộc lý do).</summary>
    public async Task CompleteAsync(Guid id, CancellationToken ct = default)
    {
        var (t, type) = await LoadTaskAsync(id, ct);
        Require(AcceptPerm(type));
        var open = await db.FieldTaskHouses.CountAsync(h => h.TaskId == id && h.Result != TaskHouseResult.Passed, ct);
        if (open > 0) throw new BusinessException("TASK_OPEN_HOUSES", $"Còn {open} nhà chưa nghiệm thu đạt", 409);
        t.Status = FieldTaskStatus.Completed;
        t.CompletedAt = DateTime.UtcNow;
        Event(t.Id, "Completed", "Nghiệm thu hoàn thành nhiệm vụ");
        await db.SaveChangesAsync(ct);
        await notifier.NotifyAsync([t.AssigneeUserId], "Nhiệm vụ đã được nghiệm thu", t.Campaign!.Name, $"/tasks/{t.Id}", "success", ct);
    }

    public async Task RedoAsync(Guid id, ReasonInput r, CancellationToken ct = default)
    {
        var (t, type) = await LoadTaskAsync(id, ct);
        Require(AcceptPerm(type));
        if (string.IsNullOrWhiteSpace(r.Reason)) throw new BusinessException("REASON_REQUIRED", "Bắt buộc nhập lý do");
        t.Status = FieldTaskStatus.Redo;
        t.CompletedAt = null;
        Event(t.Id, "Redo", "Yêu cầu làm lại: " + r.Reason.Trim());
        await db.SaveChangesAsync(ct);
        await notifier.NotifyAsync([t.AssigneeUserId], "Nhiệm vụ cần làm lại", r.Reason.Trim(), $"/tasks/{t.Id}", "warning", ct);
    }

    private Task<List<Guid>> UsersWithAsync(string perm, CancellationToken ct) => db.Users.AsNoTracking()
        .Where(u => !u.IsLocked && u.UserRoles.Any(ur => ur.Role!.RolePermissions.Any(rp => rp.PermissionCode == perm)))
        .Where(u => me.CommuneId == null || u.AdminUnitId == null || u.AdminUnitId == me.CommuneId || db.AdminUnits.Any(a => a.Id == u.AdminUnitId && a.ParentId == me.CommuneId))
        .Select(u => u.Id).ToListAsync(ct);

    /// <summary>Users that can execute field tasks of a type (assign dialog).</summary>
    public async Task<object> AssigneesAsync(CampaignType type, CancellationToken ct = default)
    {
        var perm = ExecutePerm(type);
        return await db.Users.AsNoTracking().Where(u => !u.IsLocked && u.UserRoles.Any(ur => ur.Role!.RolePermissions.Any(rp => rp.PermissionCode == perm)))
            .OrderBy(u => u.FullName).Select(u => new { u.Id, u.FullName, u.Username, Unit = u.AdminUnit != null ? u.AdminUnit.Name : null }).ToListAsync(ct);
    }

    // ======================= Stats (KS-05, TC) =======================

    private sealed record Fact(DateTime At, Guid? UserId, string? UserName, Guid? HamletId, string? Hamlet, Guid HouseId, string? Result, string? Note);

    private async Task<List<Fact>> FactsAsync(FieldStatsQuery q, DateTime fromUtc, DateTime toUtc, CancellationToken ct)
    {
        Guid? user = q.Mine ? me.UserId : q.UserId;
        List<Fact> facts;
        if (q.Type == CampaignType.Survey)
        {
            var hq = db.Houses.AsNoTracking().Where(h => h.Source == RecordSource.Survey && h.CreatedAt >= fromUtc && h.CreatedAt < toUtc);
            if (user is { } u) hq = hq.Where(h => h.CreatedBy == u);
            if (q.HamletId is { } hid) hq = hq.Where(h => h.HamletId == hid);
            if (q.CampaignId is { } cid) hq = hq.Where(h => db.FieldTaskHouses.Any(th => th.HouseId == h.Id && db.FieldTasks.Any(t => t.Id == th.TaskId && t.CampaignId == cid)));
            var rows = await hq.Select(h => new
            {
                h.CreatedAt, h.CreatedBy, h.HamletId, Hamlet = h.Hamlet != null ? h.Hamlet.Name : null, h.Id,
                Result = db.FieldTaskHouses.Where(th => th.HouseId == h.Id).OrderByDescending(th => th.AddedAt).Select(th => (TaskHouseResult?)th.Result).FirstOrDefault(),
                Note = db.FieldTaskHouses.Where(th => th.HouseId == h.Id).OrderByDescending(th => th.AddedAt).Select(th => th.ReviewNote).FirstOrDefault(),
            }).ToListAsync(ct);
            var names = await UserNamesAsync(rows.Select(r => r.CreatedBy), ct);
            facts = rows.Select(r => new Fact(r.CreatedAt, r.CreatedBy, r.CreatedBy is { } c ? names.GetValueOrDefault(c) : null, r.HamletId, r.Hamlet, r.Id, r.Result?.ToString(), r.Note)).ToList();
        }
        else
        {
            var eq = db.HousePlateEvents.AsNoTracking().Where(e => e.ToStatus == PlateStatus.Installed && e.At >= fromUtc && e.At < toUtc);
            if (user is { } u) eq = eq.Where(e => e.ByUserId == u);
            var rows = await eq.Join(db.HousePlates, e => e.PlateId, p => p.Id, (e, p) => new { e, p })
                .Join(db.Houses, x => x.p.HouseId, h => h.Id, (x, h) => new { x.e, x.p, h })
                .Where(x => q.HamletId == null || x.h.HamletId == q.HamletId)
                .Where(x => q.CampaignId == null || (x.p.InstallTaskId != null && db.FieldTasks.Any(t => t.Id == x.p.InstallTaskId && t.CampaignId == q.CampaignId)))
                .Select(x => new
                {
                    x.e.At, x.e.ByUserId, x.e.ByUserName, x.h.HamletId, Hamlet = x.h.Hamlet != null ? x.h.Hamlet.Name : null, HouseId = x.h.Id,
                    Result = db.FieldTaskHouses.Where(th => th.HouseId == x.h.Id && th.TaskId == x.p.InstallTaskId).Select(th => (TaskHouseResult?)th.Result).FirstOrDefault(),
                }).ToListAsync(ct);
            facts = rows.Select(r => new Fact(r.At, r.ByUserId, r.ByUserName, r.HamletId, r.Hamlet, r.HouseId, r.Result?.ToString(), null)).ToList();
        }
        return facts;
    }

    private async Task<Dictionary<Guid, string>> UserNamesAsync(IEnumerable<Guid?> ids, CancellationToken ct)
    {
        var list = ids.Where(i => i is not null).Select(i => i!.Value).Distinct().ToList();
        return await db.Users.AsNoTracking().Where(u => list.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
    }

    private static DateOnly VnDate(DateTime utc) => DateOnly.FromDateTime(utc.AddHours(7));

    public async Task<FieldStats> StatsAsync(FieldStatsQuery q, CancellationToken ct = default)
    {
        if (!q.Mine && !me.Has(Perms.ReportView) && !me.Has(AcceptPerm(q.Type)) && !me.Has(ManagePerm(q.Type))) q = q with { Mine = true };
        var today = VnDate(DateTime.UtcNow);
        var to = q.To ?? today;
        var from = q.From ?? to.AddDays(-29);
        if (to < from) (from, to) = (to, from);
        if (to.DayNumber - from.DayNumber > 366) from = to.AddDays(-366);
        var fromUtc = from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(-7);
        var toUtc = to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(-7);
        var facts = await FactsAsync(q, fromUtc, toUtc, ct);

        var pq = db.DailyPlans.AsNoTracking().Where(p => p.Date >= from && p.Date <= to && db.Campaigns.Any(c => c.Id == p.CampaignId && c.Type == q.Type));
        if (q.CampaignId is { } cid) pq = pq.Where(p => p.CampaignId == cid);
        var user = q.Mine ? me.UserId : q.UserId;
        if (user is { } u) pq = pq.Where(p => p.UserId == u);
        if (q.HamletId is { } hid) pq = pq.Where(p => p.HamletId == hid);
        var plans = await pq.ToListAsync(ct);

        var byDay = facts.GroupBy(f => VnDate(f.At)).ToDictionary(g => g.Key, g => g.Count());
        var planDay = plans.GroupBy(p => p.Date).ToDictionary(g => g.Key, g => g.Sum(x => x.PlannedCount));
        var days = new List<DayPoint>();
        var window = new Queue<int>();
        var sum = 0;
        // Moving average uses the 6 days before "from" too, so the first points are meaningful.
        var lead = await FactsAsync(q, fromUtc.AddDays(-6), fromUtc, ct);
        var leadByDay = lead.GroupBy(f => VnDate(f.At)).ToDictionary(g => g.Key, g => g.Count());
        for (var d = from.AddDays(-6); d < from; d = d.AddDays(1)) { var v = leadByDay.GetValueOrDefault(d); window.Enqueue(v); sum += v; }
        for (var d = from; d <= to; d = d.AddDays(1))
        {
            var v = byDay.GetValueOrDefault(d);
            window.Enqueue(v); sum += v;
            while (window.Count > 7) sum -= window.Dequeue();
            days.Add(new DayPoint(d, v, planDay.GetValueOrDefault(d), Math.Round(sum / 7.0, 2)));
        }
        var hamletPlan = plans.Where(p => p.HamletId != null).GroupBy(p => p.HamletId).ToDictionary(g => g.Key!.Value, g => g.Sum(x => x.PlannedCount));
        var userPlan = plans.Where(p => p.UserId != null).GroupBy(p => p.UserId).ToDictionary(g => g.Key!.Value, g => g.Sum(x => x.PlannedCount));
        var byHamlet = facts.GroupBy(f => (f.HamletId, f.Hamlet)).Select(g => new GroupRow(g.Key.HamletId, g.Key.Hamlet ?? "(Chưa xác định)", g.Count(),
            g.Key.HamletId is { } h ? hamletPlan.GetValueOrDefault(h) : 0, g.Count(x => x.Result == "Passed"), g.Count(x => x.Result == "Resurvey"))).OrderBy(r => r.Name).ToList();
        var byUser = facts.GroupBy(f => (f.UserId, f.UserName)).Select(g => new GroupRow(g.Key.UserId, g.Key.UserName ?? "(Không rõ)", g.Count(),
            g.Key.UserId is { } x ? userPlan.GetValueOrDefault(x) : 0, g.Count(y => y.Result == "Passed"), g.Count(y => y.Result == "Resurvey"))).OrderByDescending(r => r.Actual).ToList();
        return new FieldStats(days, byHamlet, byUser, facts.Count, plans.Sum(p => p.PlannedCount), facts.Count(f => f.Result == "Passed"), facts.Count(f => f.Result == "Resurvey"), from, to);
    }

    /// <summary>KS-05 mẫu 3: chi tiết từng hộ.</summary>
    public async Task<List<DetailRow>> DetailAsync(FieldStatsQuery q, CancellationToken ct = default)
    {
        var s = await StatsAsync(q, ct); // normalises range + permission
        var fromUtc = s.From.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(-7);
        var toUtc = s.To.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(-7);
        var facts = await FactsAsync(q.Mine || (!me.Has(Perms.ReportView) && !me.Has(AcceptPerm(q.Type))) ? q with { Mine = true } : q, fromUtc, toUtc, ct);
        var ids = facts.Select(f => f.HouseId).Distinct().ToList();
        var houses = await db.Houses.AsNoTracking().Where(h => ids.Contains(h.Id)).Select(h => new
        {
            h.Id, h.HouseCode, h.CurrentNumber, Street = h.Street != null ? h.Street.Name : h.RawStreetName, h.OwnerName, h.NewAddress, h.LocationAccuracyM,
        }).ToDictionaryAsync(h => h.Id, ct);
        var labels = EnumLabels.All[nameof(TaskHouseResult)];
        return facts.OrderBy(f => f.At).Where(f => houses.ContainsKey(f.HouseId)).Select(f =>
        {
            var h = houses[f.HouseId];
            return new DetailRow(h.HouseCode, h.CurrentNumber, h.Street, f.Hamlet, h.OwnerName, h.NewAddress, f.At, f.UserName,
                f.Result is null ? "Chưa giao nhiệm vụ" : labels.GetValueOrDefault(f.Result, f.Result), f.Note, h.LocationAccuracyM);
        }).ToList();
    }
}
