using BlueAddress.Application.Common;
using BlueAddress.Application.Numbering;
using BlueAddress.Application.Settings;
using BlueAddress.Domain;
using BlueAddress.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BlueAddress.Infrastructure.Services;

public class WarningQuery
{
    public WarningType? Type { get; set; }
    public WarningStatus? Status { get; set; }
    public Guid? StreetId { get; set; }
    public Guid? HamletId { get; set; }
    public string? Q { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 50;
}

/// <summary>
/// §9 Kiểm tra quy tắc đánh số: trùng số, sai chẵn/lẻ so với phía thực tế, sai thứ tự trên tuyến, số phụ không có số chính, nhà xa tuyến.
/// Chạy hằng đêm (Hangfire) và theo yêu cầu. Cảnh báo có fingerprint ổn định: không tạo lại cảnh báo đã "Bỏ qua",
/// tự chuyển "Đã xử lý" khi vi phạm không còn.
/// </summary>
public class RuleCheckService(AppDbContext db, ICurrentUser me, ISettingsService settings, INotifier notifier, ILogger<RuleCheckService> log)
{
    private sealed record Row(Guid Id, Guid? StreetId, Guid CommuneId, string? Number, int? Main, string? Suffix, Parity? Side, Side? ComputedSide, double? Chainage, double? Dist);
    private sealed record Found(WarningType Type, Guid HouseId, Guid? RelatedId, Guid? StreetId, Guid CommuneId, string Message)
    {
        public string Fingerprint => $"{Type}:{HouseId}:{RelatedId}";
    }

    public async Task<object> RunAsync(CancellationToken ct = default)
    {
        db.EnterSystemScope();
        var s = await settings.GetAsync(ct);
        var streets = await db.Streets.AsNoTracking().Select(x => new { x.Id, x.Name, x.OddSide }).ToDictionaryAsync(x => x.Id, ct);
        var rows = await db.Houses.AsNoTracking().Where(h => h.StreetId != null || h.DistanceToStreetM != null)
            .Select(h => new Row(h.Id, h.StreetId, h.CommuneId, h.CurrentNumber, h.MainNumber, h.SubSuffix, h.Side, h.ComputedSide, h.ChainageM, h.DistanceToStreetM)).ToListAsync(ct);
        var found = new List<Found>();

        foreach (var g in rows.Where(r => r.StreetId != null).GroupBy(r => r.StreetId!.Value))
        {
            var st = streets.GetValueOrDefault(g.Key);
            if (st is null) continue;
            var name = st.Name;
            // Duplicate: same normalized number on the same street.
            foreach (var dup in g.Where(r => r.Number != null).GroupBy(r => r.Number!.Trim().ToUpperInvariant()).Where(d => d.Count() > 1))
            {
                var list = dup.OrderBy(r => r.Id).ToList();
                for (var i = 1; i < list.Count; i++)
                    found.Add(new(WarningType.Duplicate, list[i].Id, list[0].Id, g.Key, list[i].CommuneId, $"Số {dup.First().Number} {name} trùng với {list.Count - 1} hồ sơ khác"));
            }
            // Parity vs the side the house actually stands on.
            foreach (var r in g.Where(r => r.Main != null && r.ComputedSide != null))
            {
                var expected = ParityRules.ParityOf(r.ComputedSide!.Value, st.OddSide);
                if (!ParityRules.Matches(r.Main!.Value, expected))
                    found.Add(new(WarningType.WrongParity, r.Id, null, g.Key, r.CommuneId, $"Số {r.Number} là số {(r.Main % 2 == 0 ? "chẵn" : "lẻ")} nhưng nhà nằm ở phía {(expected == Parity.Odd ? "lẻ" : "chẵn")} của {name}"));
            }
            // Order: along each side, main numbers must not decrease with distance from the start (tolerance 5 m for houses side by side).
            foreach (var side in g.Where(r => r.Main != null && r.Chainage != null && r.ComputedSide != null && r.Suffix == null).GroupBy(r => r.ComputedSide))
            {
                var seq = side.OrderBy(r => r.Chainage).ToList();
                for (var i = 1; i < seq.Count - 1; i++)
                {
                    var (prev, cur, next) = (seq[i - 1], seq[i], seq[i + 1]);
                    // Out of order relative to both neighbours = this house is the misplaced one (avoids flagging a whole run).
                    if (cur.Main < prev.Main && cur.Main < next.Main && prev.Main <= next.Main && cur.Chainage - prev.Chainage > 5)
                        found.Add(new(WarningType.WrongOrder, cur.Id, prev.Id, g.Key, cur.CommuneId, $"Số {cur.Number} nằm sau số {prev.Number} theo hướng đánh số của {name} (cách đầu tuyến {cur.Chainage:0} m)"));
                    else if (cur.Main > prev.Main && cur.Main > next.Main && prev.Main <= next.Main && next.Chainage - cur.Chainage > 5)
                        found.Add(new(WarningType.WrongOrder, cur.Id, next.Id, g.Key, cur.CommuneId, $"Số {cur.Number} nằm trước số {next.Number} theo hướng đánh số của {name} (cách đầu tuyến {cur.Chainage:0} m)"));
                }
            }
            // Sub-number without its main number.
            var mains = g.Where(r => r.Main != null && r.Suffix == null).Select(r => r.Main!.Value).ToHashSet();
            foreach (var r in g.Where(r => r.Suffix != null && r.Main != null && !mains.Contains(r.Main.Value)))
                found.Add(new(WarningType.SubWithoutMain, r.Id, null, g.Key, r.CommuneId, $"Số phụ {r.Number} {name} không có số chính {r.Main}"));
        }
        foreach (var r in rows.Where(r => r.Dist > s.FarFromStreetM))
            found.Add(new(WarningType.FarFromStreet, r.Id, null, r.StreetId, r.CommuneId, $"Nhà cách tim tuyến {r.Dist:0} m (ngưỡng {s.FarFromStreetM} m)"));

        // Sync with stored warnings.
        var now = DateTime.UtcNow;
        var existing = await db.RuleWarnings.ToDictionaryAsync(w => w.Fingerprint, ct);
        var current = found.GroupBy(f => f.Fingerprint).Select(g => g.First()).ToDictionary(f => f.Fingerprint);
        int created = 0, resolved = 0, reopened = 0;
        AuditInterceptor.Suppress.Value = true;
        try
        {
            foreach (var (fp, f) in current)
            {
                if (existing.TryGetValue(fp, out var w))
                {
                    w.Message = f.Message;
                    if (w.Status == WarningStatus.Resolved) { w.Status = WarningStatus.New; w.HandledAt = null; w.HandleNote = "Tự động mở lại: vi phạm xuất hiện lại"; reopened++; }
                }
                else
                {
                    db.RuleWarnings.Add(new RuleWarning { Type = f.Type, HouseId = f.HouseId, RelatedHouseId = f.RelatedId, StreetId = f.StreetId, CommuneId = f.CommuneId, Message = f.Message, CreatedAt = now, Fingerprint = fp });
                    created++;
                }
            }
            foreach (var w in existing.Values.Where(w => !current.ContainsKey(w.Fingerprint) && w.Status is WarningStatus.New or WarningStatus.Processing))
            {
                w.Status = WarningStatus.Resolved; w.HandledAt = now; w.HandleNote = "Tự động: vi phạm không còn"; resolved++;
            }
            await db.SaveChangesAsync(ct);
            // House flag = has an open warning.
            await db.Database.ExecuteSqlRawAsync("""
                UPDATE houses h SET has_rule_warning = EXISTS (SELECT 1 FROM rule_warnings w WHERE w.house_id = h.id AND w.status IN ('New','Processing'))
                WHERE h.has_rule_warning <> EXISTS (SELECT 1 FROM rule_warnings w WHERE w.house_id = h.id AND w.status IN ('New','Processing'))
                """, ct);
        }
        finally { AuditInterceptor.Suppress.Value = false; }
        var open = current.Count - existing.Values.Count(w => w.Status == WarningStatus.Ignored && current.ContainsKey(w.Fingerprint));
        log.LogInformation("Rule check: {Found} violations, {Created} new, {Resolved} auto-resolved, {Reopened} reopened", current.Count, created, resolved, reopened);
        await notifier.BroadcastAsync("warnings");
        return new { found = current.Count, open, created, resolved, reopened, byType = current.Values.GroupBy(f => f.Type.ToString()).ToDictionary(g => g.Key, g => g.Count()) };
    }

    public async Task<object> ListAsync(WarningQuery q, CancellationToken ct)
    {
        // Join houses so QT-06 hamlet scope applies.
        var query = from w in db.RuleWarnings.AsNoTracking()
                    join h in db.Houses.AsNoTracking() on w.HouseId equals h.Id
                    select new { w, h };
        if (q.Type is not null) query = query.Where(x => x.w.Type == q.Type);
        if (q.Status is not null) query = query.Where(x => x.w.Status == q.Status);
        else query = query.Where(x => x.w.Status == WarningStatus.New || x.w.Status == WarningStatus.Processing);
        if (q.StreetId is not null) query = query.Where(x => x.w.StreetId == q.StreetId);
        if (q.HamletId is not null) query = query.Where(x => x.h.HamletId == q.HamletId);
        if (!string.IsNullOrWhiteSpace(q.Q)) { var k = q.Q.Trim(); query = query.Where(x => x.h.HouseCode.Contains(k) || (x.h.CurrentNumber != null && x.h.CurrentNumber == k) || x.w.Message.Contains(k)); }
        var total = await query.CountAsync(ct);
        var counts = await query.GroupBy(x => x.w.Type).Select(g => new { g.Key, C = g.Count() }).ToListAsync(ct);
        var size = Math.Clamp(q.PageSize, 1, 500);
        var items = await query.OrderBy(x => x.w.Type).ThenBy(x => x.w.StreetId).ThenBy(x => x.h.MainNumber).Skip((Math.Max(q.Page, 1) - 1) * size).Take(size)
            .Select(x => new
            {
                x.w.Id, x.w.Type, x.w.Status, x.w.Message, x.w.CreatedAt, x.w.HandledAt, x.w.HandleNote, x.w.RelatedHouseId,
                HouseId = x.h.Id, x.h.HouseCode, x.h.CurrentNumber, x.h.NewAddress, Street = x.h.Street!.Name, Hamlet = x.h.Hamlet!.Name,
                Lng = x.h.Location != null ? x.h.Location.X : (double?)null, Lat = x.h.Location != null ? x.h.Location.Y : (double?)null,
            }).ToListAsync(ct);
        return new { total, items, counts = counts.ToDictionary(c => c.Key.ToString(), c => c.C) };
    }

    public async Task<object> HandleAsync(List<Guid> ids, WarningStatus status, string? note, CancellationToken ct)
    {
        if (status == WarningStatus.Ignored && string.IsNullOrWhiteSpace(note)) throw new BusinessException("VALIDATION", "Phải ghi lý do khi bỏ qua cảnh báo");
        var visible = db.Houses.Select(h => h.Id);
        var list = await db.RuleWarnings.Where(w => ids.Contains(w.Id) && visible.Contains(w.HouseId)).ToListAsync(ct);
        var now = DateTime.UtcNow;
        foreach (var w in list) { w.Status = status; w.HandleNote = note; w.HandledBy = me.UserId; w.HandledAt = status is WarningStatus.Resolved or WarningStatus.Ignored ? now : null; }
        await db.SaveChangesAsync(ct);
        var houseIds = list.Select(w => w.HouseId).Distinct().ToList();
        await db.Houses.Where(h => houseIds.Contains(h.Id)).ExecuteUpdateAsync(u => u.SetProperty(h => h.HasRuleWarning,
            h => db.RuleWarnings.Any(w => w.HouseId == h.Id && (w.Status == WarningStatus.New || w.Status == WarningStatus.Processing))), ct);
        return new { updated = list.Count };
    }
}
