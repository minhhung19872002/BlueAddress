using System.Text.Json;
using BlueAddress.Application.Common;
using BlueAddress.Application.Features.Houses;
using BlueAddress.Application.Numbering;
using BlueAddress.Application.Settings;
using BlueAddress.Domain;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace BlueAddress.Application.Features.Plans;

public class PlanInput
{
    public string? Code { get; set; }
    public string Name { get; set; } = "";
    public Guid StreetId { get; set; }
    public PlanScope Scope { get; set; } = PlanScope.Whole;
    public double? FromChainageM { get; set; }
    public double? ToChainageM { get; set; }
    public bool SplitOddEven { get; set; } = true;
    public Side? OddSide { get; set; }
    public int StartNumber { get; set; } = 1;
    public int? Step { get; set; }
    public NumberingMethod Method { get; set; } = NumberingMethod.Sequential;
    public double DistanceUnitM { get; set; } = 2;
}

public class PlanAddHouses
{
    /// <summary>"All houses of the street within the plan scope".</summary>
    public bool AllInScope { get; set; }
    public List<Guid>? HouseIds { get; set; }
    /// <summary>Lasso selection on the map: polygon ring [[lng,lat],…].</summary>
    public List<double[]>? Polygon { get; set; }
}

public class PlanItemUpdate
{
    public string? ProposedNumber { get; set; }
    public Side? Side { get; set; }
    /// <summary>true = clear the manual override and let the generator decide again.</summary>
    public bool ResetOverride { get; set; }
}

public class PlanListQuery
{
    public PlanStatus? Status { get; set; }
    public Guid? StreetId { get; set; }
    public string? Q { get; set; }
}

/// <summary>PA-01 Lập phương án, PA-02 chọn nhà + sinh số, PA-03 kiểm tra hợp lệ, PA-04 trình duyệt / phê duyệt.</summary>
public class PlanService(IAppDbContext db, ICurrentUser me, ISettingsService settings, INotifier notifier)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static PlanConfig Cfg(NumberingPlan p) => new(p.SplitOddEven, p.OddSide, p.StartNumber, p.Step, p.Method, p.DistanceUnitM,
        p.Scope == PlanScope.Segment ? p.FromChainageM : null, p.Scope == PlanScope.Segment ? p.ToChainageM : null);

    // ---------- PA-01 ----------

    public async Task<object> ListAsync(PlanListQuery q, CancellationToken ct)
    {
        var query = db.NumberingPlans.AsNoTracking();
        if (q.Status is not null) query = query.Where(p => p.Status == q.Status);
        if (q.StreetId is not null) query = query.Where(p => p.StreetId == q.StreetId);
        if (!string.IsNullOrWhiteSpace(q.Q)) { var k = q.Q.Trim().ToLower(); query = query.Where(p => p.Code.ToLower().Contains(k) || p.Name.ToLower().Contains(k) || p.Street!.Name.ToLower().Contains(k)); }
        return await query.OrderByDescending(p => p.CreatedAt).Select(p => new
        {
            p.Id, p.Code, p.Name, p.StreetId, Street = p.Street!.Name, p.Status, p.Method, p.SplitOddEven, p.Scope, p.FromChainageM, p.ToChainageM,
            Items = p.Items.Count, Changed = p.Items.Count(i => i.ProposedNumber != null && i.ProposedNumber != i.OldNumber),
            p.CreatedAt, p.SubmittedAt, p.ApprovedAt, p.RejectReason,
        }).ToListAsync(ct);
    }

    public async Task<object> GetAsync(Guid id, CancellationToken ct)
    {
        var p = await db.NumberingPlans.AsNoTracking().Include(x => x.Street).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Không tìm thấy phương án");
        var items = await db.NumberingPlanItems.AsNoTracking().Where(i => i.PlanId == id)
            .Select(i => new
            {
                i.Id, i.HouseId, i.Side, i.OrderIndex, i.OldNumber, i.ProposedNumber, i.IsManualOverride, i.ValidationErrorsJson,
                i.House!.HouseCode, i.House.CurrentNumber, i.House.ChainageM, i.House.ComputedSide, i.House.OwnerName, i.House.NeedsPlate,
                Hamlet = i.House.Hamlet!.Name,
                Lng = i.House.Location != null ? i.House.Location.X : (double?)null, Lat = i.House.Location != null ? i.House.Location.Y : (double?)null,
            }).ToListAsync(ct);
        var rows = items.OrderBy(i => i.Side).ThenBy(i => i.ChainageM ?? double.MaxValue).Select(i => new
        {
            i.Id, i.HouseId, i.HouseCode, i.Side, i.ComputedSide, i.OrderIndex, i.OldNumber, i.CurrentNumber, i.ProposedNumber, i.IsManualOverride,
            i.ChainageM, i.OwnerName, i.Hamlet, i.Lng, i.Lat, i.NeedsPlate,
            Diff = Diff(i.OldNumber, i.ProposedNumber),
            Issues = i.ValidationErrorsJson is null ? [] : JsonSerializer.Deserialize<List<PlanIssue>>(i.ValidationErrorsJson, Json)!,
        }).ToList();
        return new
        {
            p.Id, p.Code, p.Name, p.StreetId, Street = p.Street?.Name, StreetLengthM = p.Street?.LengthM, p.Scope, p.FromChainageM, p.ToChainageM, p.SplitOddEven, p.OddSide,
            p.StartNumber, p.Step, p.Method, p.DistanceUnitM, p.Status, p.CreatedAt, p.SubmittedAt, p.ApprovedAt, p.RejectReason, p.Version,
            StreetGeometry = p.Street?.Geometry is { } g ? g.Coordinates.Select(c => new[] { c.X, c.Y }).ToList() : null,
            Items = rows,
            Summary = new
            {
                Total = rows.Count, Changed = rows.Count(r => r.ProposedNumber != null && r.ProposedNumber != r.OldNumber), New = rows.Count(r => r.OldNumber == null && r.ProposedNumber != null),
                Critical = rows.Count(r => r.Issues.Any(x => x.Severity == "Nghiêm trọng")), Warning = rows.Count(r => r.Issues.Any(x => x.Severity != "Nghiêm trọng")),
            },
        };
    }

    /// <summary>"+2", "-4", "mới", "số phụ" — so sánh số cũ / số đề xuất.</summary>
    public static string? Diff(string? oldN, string? newN)
    {
        if (newN is null) return null;
        if (oldN is null) return "Cấp mới";
        if (HouseNumber.Normalize(oldN) == HouseNumber.Normalize(newN)) return "Giữ nguyên";
        if (HouseNumber.TryParse(oldN, out var a) && HouseNumber.TryParse(newN, out var b))
        {
            var d = b.Main - a.Main;
            return d == 0 ? "Đổi số phụ" : (d > 0 ? "+" : "") + d;
        }
        return "Đổi";
    }

    public async Task<Guid> CreateAsync(PlanInput input, CancellationToken ct)
    {
        var st = await db.Streets.AsNoTracking().FirstOrDefaultAsync(s => s.Id == input.StreetId, ct) ?? throw new BusinessException("PLAN_STREET", "Tuyến không tồn tại");
        var p = new NumberingPlan { StreetId = st.Id, CommuneId = st.AdminUnitId };
        Apply(p, input, st);
        p.Code = string.IsNullOrWhiteSpace(input.Code) ? await NextCodeAsync(ct) : input.Code.Trim().ToUpperInvariant();
        if (await db.NumberingPlans.IgnoreQueryFilters().AnyAsync(x => x.Code == p.Code && !x.IsDeleted, ct)) throw new BusinessException("PLAN_CODE_DUP", $"Mã phương án {p.Code} đã tồn tại", 409);
        db.NumberingPlans.Add(p);
        await db.SaveChangesAsync(ct);
        return p.Id;
    }

    private async Task<string> NextCodeAsync(CancellationToken ct)
    {
        var prefix = $"PA-{DateTime.UtcNow.AddHours(7):yyyy}-";
        var last = await db.NumberingPlans.IgnoreQueryFilters().Where(x => x.Code.StartsWith(prefix)).Select(x => x.Code).ToListAsync(ct);
        var n = last.Select(c => int.TryParse(c[prefix.Length..], out var v) ? v : 0).DefaultIfEmpty(0).Max() + 1;
        return $"{prefix}{n:000}";
    }

    private static void Apply(NumberingPlan p, PlanInput i, Street st)
    {
        if (string.IsNullOrWhiteSpace(i.Name)) throw new BusinessException("VALIDATION", "Phải nhập tên phương án");
        if (i.Scope == PlanScope.Segment)
        {
            if (i.FromChainageM is null || i.ToChainageM is null || i.FromChainageM < 0 || i.ToChainageM <= i.FromChainageM)
                throw new BusinessException("PLAN_SCOPE", "Đoạn tuyến không hợp lệ: 'Từ (m)' phải nhỏ hơn 'Đến (m)'");
        }
        if (i.StartNumber < 1) throw new BusinessException("VALIDATION", "Số bắt đầu phải ≥ 1");
        if (i.Method == NumberingMethod.Distance && i.DistanceUnitM <= 0) throw new BusinessException("VALIDATION", "Khoảng cách quy ước phải > 0");
        p.Name = i.Name.Trim(); p.Scope = i.Scope;
        p.FromChainageM = i.Scope == PlanScope.Segment ? i.FromChainageM : null; p.ToChainageM = i.Scope == PlanScope.Segment ? i.ToChainageM : null;
        p.SplitOddEven = i.SplitOddEven; p.OddSide = i.OddSide ?? st.OddSide; p.StartNumber = i.StartNumber;
        p.Step = i.Step is > 0 ? i.Step.Value : (i.SplitOddEven ? 2 : 1);
        p.Method = i.Method; p.DistanceUnitM = i.DistanceUnitM;
    }

    private async Task<NumberingPlan> EditableAsync(Guid id, CancellationToken ct)
    {
        var p = await db.NumberingPlans.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Không tìm thấy phương án");
        if (p.Status is not (PlanStatus.Draft or PlanStatus.Rejected)) throw new BusinessException("PLAN_LOCKED", "Chỉ sửa được phương án ở trạng thái Nháp hoặc Bị từ chối", 409);
        return p;
    }

    public async Task UpdateAsync(Guid id, PlanInput input, CancellationToken ct)
    {
        var p = await EditableAsync(id, ct);
        var st = await db.Streets.AsNoTracking().FirstAsync(s => s.Id == p.StreetId, ct);
        Apply(p, input, st);
        if (p.Status == PlanStatus.Rejected) p.Status = PlanStatus.Draft;
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var p = await EditableAsync(id, ct);
        db.NumberingPlans.Remove(p); // soft delete via interceptor
        await db.SaveChangesAsync(ct);
    }

    // ---------- PA-02 ----------

    public async Task<object> AddHousesAsync(Guid id, PlanAddHouses req, CancellationToken ct)
    {
        var p = await EditableAsync(id, ct);
        var q = db.Houses.Where(h => h.StreetId == p.StreetId);
        if (req.AllInScope)
        {
            if (p.Scope == PlanScope.Segment) q = q.Where(h => h.ChainageM != null && h.ChainageM >= p.FromChainageM && h.ChainageM <= p.ToChainageM);
        }
        else if (req.Polygon is { Count: >= 3 })
        {
            var ring = req.Polygon.Select(c => new Coordinate(c[0], c[1])).ToList();
            if (!ring[0].Equals2D(ring[^1])) ring.Add(ring[0]);
            var poly = GeoMath.Factory.CreatePolygon(ring.ToArray());
            q = q.Where(h => h.Location != null && poly.Contains(h.Location));
        }
        else if (req.HouseIds is { Count: > 0 }) q = q.Where(h => req.HouseIds.Contains(h.Id));
        else throw new BusinessException("VALIDATION", "Chưa chọn nhà");
        var existing = await db.NumberingPlanItems.Where(i => i.PlanId == id).Select(i => i.HouseId).ToListAsync(ct);
        var houses = await q.Where(h => !existing.Contains(h.Id)).Select(h => new { h.Id, h.ComputedSide, h.CurrentNumber }).ToListAsync(ct);
        // A house can only be in one open plan at a time.
        var busy = await db.NumberingPlanItems.Where(i => i.PlanId != id && houses.Select(h => h.Id).Contains(i.HouseId))
            .Join(db.NumberingPlans.Where(x => x.Status == PlanStatus.Draft || x.Status == PlanStatus.Pending), i => i.PlanId, x => x.Id, (i, x) => new { i.HouseId, x.Code }).ToListAsync(ct);
        var busyIds = busy.Select(b => b.HouseId).ToHashSet();
        foreach (var h in houses.Where(h => !busyIds.Contains(h.Id)))
            db.NumberingPlanItems.Add(new NumberingPlanItem { PlanId = id, HouseId = h.Id, Side = h.ComputedSide, OldNumber = h.CurrentNumber });
        await db.SaveChangesAsync(ct);
        return new { added = houses.Count - busyIds.Count, skippedInOtherPlans = busy.Select(b => b.Code).Distinct().ToList(), skipped = busyIds.Count };
    }

    public async Task<object> RemoveItemsAsync(Guid id, List<Guid> itemIds, CancellationToken ct)
    {
        await EditableAsync(id, ct);
        var n = await db.NumberingPlanItems.Where(i => i.PlanId == id && itemIds.Contains(i.Id)).ExecuteDeleteAsync(ct);
        return new { removed = n };
    }

    public async Task UpdateItemAsync(Guid id, Guid itemId, PlanItemUpdate u, CancellationToken ct)
    {
        await EditableAsync(id, ct);
        var it = await db.NumberingPlanItems.FirstOrDefaultAsync(i => i.PlanId == id && i.Id == itemId, ct) ?? throw new NotFoundException();
        if (u.Side is not null) it.Side = u.Side;
        if (u.ResetOverride) it.IsManualOverride = false;
        else if (u.ProposedNumber is not null)
        {
            var n = u.ProposedNumber.Trim();
            if (n.Length == 0) { it.ProposedNumber = null; it.IsManualOverride = false; }
            else
            {
                if (!HouseNumber.TryParse(n, out var hn)) throw new BusinessException("NUMBER_FORMAT", $"Số '{n}' không đúng định dạng (VD: 15, 15A, 15/1)");
                it.ProposedNumber = hn.ToString(); it.IsManualOverride = true;
            }
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Sinh số tự động (giữ các dòng sửa tay), rồi kiểm tra hợp lệ.</summary>
    public async Task<object> GenerateAsync(Guid id, CancellationToken ct)
    {
        var p = await EditableAsync(id, ct);
        var items = await db.NumberingPlanItems.Include(i => i.House).Where(i => i.PlanId == id).ToListAsync(ct);
        var input = items.Select(i => new PlanHouse(i.HouseId, i.Side, i.House!.ChainageM, i.OldNumber, i.ProposedNumber, i.IsManualOverride, i.House.Location != null)).ToList();
        var numbers = PlanEngine.Generate(Cfg(p), input);
        foreach (var it in items)
        {
            if (!it.IsManualOverride) it.ProposedNumber = numbers.GetValueOrDefault(it.HouseId);
        }
        // Order index per side by chainage.
        foreach (var g in items.GroupBy(i => p.SplitOddEven ? i.Side : null))
        {
            var k = 0;
            foreach (var it in g.OrderBy(i => i.House!.ChainageM ?? double.MaxValue)) it.OrderIndex = k++;
        }
        await db.SaveChangesAsync(ct);
        return await ValidateAsync(id, ct);
    }

    // ---------- PA-03 ----------

    public async Task<object> ValidateAsync(Guid id, CancellationToken ct)
    {
        var p = await db.NumberingPlans.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        var (issues, items) = await CheckAsync(p, ct);
        foreach (var it in items)
        {
            var mine = issues.Where(i => i.HouseId == it.HouseId).ToList();
            it.ValidationErrorsJson = mine.Count == 0 ? null : JsonSerializer.Serialize(mine, Json);
        }
        await db.SaveChangesAsync(ct);
        return new
        {
            Critical = issues.Count(i => i.Severity == "Nghiêm trọng"), Warning = issues.Count(i => i.Severity != "Nghiêm trọng"),
            ByCode = issues.GroupBy(i => i.Code).ToDictionary(g => g.Key, g => g.Count()),
            CanSubmit = items.Count > 0 && issues.All(i => i.Severity != "Nghiêm trọng"),
        };
    }

    private async Task<(List<PlanIssue>, List<NumberingPlanItem>)> CheckAsync(NumberingPlan p, CancellationToken ct)
    {
        var items = await db.NumberingPlanItems.Include(i => i.House).Where(i => i.PlanId == p.Id).ToListAsync(ct);
        var inPlan = items.Select(i => i.HouseId).ToList();
        // Numbers already used on the street by houses outside the plan (all scopes: duplicates matter across hamlets).
        var outside = await db.Houses.IgnoreQueryFilters().Where(h => !h.IsDeleted && h.StreetId == p.StreetId && h.CurrentNumber != null && !inPlan.Contains(h.Id))
            .Select(h => h.CurrentNumber!).ToListAsync(ct);
        var input = items.Select(i => new PlanHouse(i.HouseId, i.Side, i.House!.ChainageM, i.OldNumber, i.ProposedNumber, i.IsManualOverride, i.House.Location != null)).ToList();
        return (PlanEngine.Validate(Cfg(p), input, outside), items);
    }

    // ---------- PA-04 ----------

    public async Task SubmitAsync(Guid id, CancellationToken ct)
    {
        var p = await EditableAsync(id, ct);
        var (issues, items) = await CheckAsync(p, ct);
        if (items.Count == 0) throw new BusinessException("PLAN_EMPTY", "Phương án chưa có nhà nào");
        var critical = issues.Count(i => i.Severity == "Nghiêm trọng");
        if (critical > 0) throw new BusinessException("PLAN_INVALID", $"Còn {critical} lỗi nghiêm trọng, chưa thể trình duyệt. Bấm 'Kiểm tra' để xem chi tiết.", 422);
        p.Status = PlanStatus.Pending; p.SubmittedAt = DateTime.UtcNow; p.SubmittedBy = me.UserId; p.RejectReason = null;
        await db.SaveChangesAsync(ct);
        var approvers = await db.Users.AsNoTracking()
            .Where(u => !u.IsLocked && u.UserRoles.Any(ur => ur.Role!.RolePermissions.Any(rp => rp.PermissionCode == Perms.PlanApprove)))
            .Where(u => u.AccountLevel == AccountLevel.System || u.AdminUnitId == p.CommuneId).Select(u => u.Id).ToListAsync(ct);
        await notifier.NotifyAsync(approvers.Where(u => u != me.UserId), $"Phương án {p.Code} chờ phê duyệt", $"{me.FullName} trình phương án \"{p.Name}\" ({items.Count} nhà)", $"/plans/{p.Id}", "plan", ct);
    }

    public async Task RejectAsync(Guid id, string reason, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessException("VALIDATION", "Từ chối phải ghi lý do");
        var p = await db.NumberingPlans.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        if (p.Status != PlanStatus.Pending) throw new BusinessException("PLAN_NOT_PENDING", "Phương án không ở trạng thái chờ duyệt", 409);
        p.Status = PlanStatus.Rejected; p.RejectReason = reason.Trim(); p.ApprovedBy = me.UserId; p.ApprovedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        if (p.SubmittedBy is { } sb) await notifier.NotifyAsync([sb], $"Phương án {p.Code} bị từ chối", reason, $"/plans/{p.Id}", "plan", ct);
    }

    /// <summary>
    /// Phê duyệt (một transaction): số đề xuất → số chính thức, ghi lịch sử địa chỉ (Cấp mới / Cấp đổi), NumberStatus = Đã có số,
    /// tạo biển số "Đã cấp" cho nhà cần gắn biển, cập nhật dashboard.
    /// </summary>
    public async Task<object> ApproveAsync(Guid id, string? decisionNo, CancellationToken ct)
    {
        var p = await db.NumberingPlans.Include(x => x.Street).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException();
        if (p.Status != PlanStatus.Pending) throw new BusinessException("PLAN_NOT_PENDING", "Phương án không ở trạng thái chờ duyệt", 409);
        var (issues, items) = await CheckAsync(p, ct);
        if (issues.Any(i => i.Severity == "Nghiêm trọng")) throw new BusinessException("PLAN_INVALID", "Dữ liệu đã thay đổi sau khi trình, phương án còn lỗi nghiêm trọng. Đề nghị trả lại để sửa.", 422);
        var s = await settings.GetAsync(ct);
        var commune = await db.AdminUnits.AsNoTracking().FirstAsync(a => a.Id == p.CommuneId, ct);
        var hamlets = await db.AdminUnits.AsNoTracking().Where(a => a.ParentId == commune.Id).ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var statusId = await db.RecordStatuses.AsNoTracking().Where(r => r.Code == "HN_HAS").Select(r => (Guid?)r.Id).FirstOrDefaultAsync(ct);
        var now = DateTime.UtcNow;
        int changed = 0, created = 0, plates = 0;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        foreach (var it in items.Where(i => i.ProposedNumber is not null))
        {
            var h = it.House!;
            var oldNumber = h.CurrentNumber; var oldAddress = h.NewAddress;
            var same = oldNumber is not null && HouseNumber.Normalize(oldNumber) == HouseNumber.Normalize(it.ProposedNumber);
            if (!same)
            {
                HouseNumber.TryParse(it.ProposedNumber, out var hn);
                h.CurrentNumber = hn.ToString(); h.MainNumber = hn.Main; h.SubSuffix = hn.Suffix; h.NumberType = hn.IsSub ? NumberType.Sub : NumberType.Main;
                h.Side = hn.Parity;
                h.NewAddress = AddressFormatter.Format(h.CurrentNumber, p.Street!.Name, h.HamletId is { } hid ? hamlets.GetValueOrDefault(hid) : null, commune.Name, s.ProvinceName);
                var type = oldNumber is null ? AddressChangeType.New : AddressChangeType.Change;
                if (type == AddressChangeType.New) created++; else changed++;
                db.HouseAddressHistory.Add(new HouseAddressHistory
                {
                    HouseId = h.Id, OldNumber = oldNumber, NewNumber = h.CurrentNumber, OldAddress = oldAddress, NewAddress = h.NewAddress, ChangeType = type,
                    Reason = $"Phê duyệt phương án {p.Code}", DecisionNo = decisionNo, EffectiveDate = DateOnly.FromDateTime(now.AddHours(7)),
                    ChangedBy = me.UserId, ChangedByName = me.FullName, ChangedAt = now,
                });
                if (h.NeedsPlate)
                {
                    // Old plate (if any) is revoked, a new plate is issued.
                    var olds = await db.HousePlates.Where(x => x.HouseId == h.Id && x.Status != PlateStatus.Revoked).ToListAsync(ct);
                    foreach (var o in olds)
                    {
                        db.HousePlateEvents.Add(new HousePlateEvent { PlateId = o.Id, FromStatus = o.Status, ToStatus = PlateStatus.Revoked, Note = $"Thu hồi do đổi số theo phương án {p.Code}", ByUserId = me.UserId, ByUserName = me.FullName, At = now });
                        o.Status = PlateStatus.Revoked; o.RevokedAt = now; o.RevokeReason = $"Đổi số theo phương án {p.Code}";
                    }
                    var plate = new HousePlate { HouseId = h.Id, PlateNumber = $"{h.CurrentNumber}/{p.Street!.Code}", IssueType = olds.Count > 0 ? PlateIssueType.Change : PlateIssueType.New, Status = PlateStatus.Issued, IssuedAt = now };
                    db.HousePlates.Add(plate);
                    db.HousePlateEvents.Add(new HousePlateEvent { PlateId = plate.Id, ToStatus = PlateStatus.Issued, Note = $"Cấp theo phương án {p.Code}", ByUserId = me.UserId, ByUserName = me.FullName, At = now });
                    h.PlateStatus = PlateStatus.Issued;
                    plates++;
                }
            }
            h.NumberStatus = NumberStatus.HasNumber;
            if (statusId is not null) h.StatusId = statusId;
            h.NumberEditableUntil = now; // locked: later changes need house.edit_number_after_lock (HS-03)
        }
        p.Status = PlanStatus.Approved; p.ApprovedBy = me.UserId; p.ApprovedAt = now;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        if (p.SubmittedBy is { } sb && sb != me.UserId) await notifier.NotifyAsync([sb], $"Phương án {p.Code} đã được phê duyệt", $"{created} cấp mới, {changed} cấp đổi, {plates} biển số", $"/plans/{p.Id}", "plan", ct);
        await notifier.BroadcastAsync("houses");
        await notifier.BroadcastAsync("dashboard");
        return new { created, changed, plates };
    }
}
