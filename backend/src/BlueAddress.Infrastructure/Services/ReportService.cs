using BlueAddress.Application.Common;
using BlueAddress.Domain;
using BlueAddress.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BlueAddress.Infrastructure.Services;

/// <summary>Column of a generic report table. <c>Kind</c>: text | num | pct | date.</summary>
public record ReportCol(string Key, string Title, string Kind = "text", double Width = 16);
/// <summary>Chart hint for the web viewer: x = column index of the category, series = numeric column indexes.</summary>
public record ReportChart(string Type, int X, int[] Series, bool Stacked = false);
/// <summary>
/// Tabular report shared by the web viewer (table + chart), Excel and PDF export (BC-01..02, 6 báo cáo theo tiêu chí 15–20).
/// Rows carry an optional id in <c>Ids</c> (same order) so the UI can drill down.
/// </summary>
public record ReportTable(string Key, string Title, string? Subtitle, List<ReportCol> Columns, List<object?[]> Rows, ReportChart? Chart = null,
    List<string?>? Ids = null, List<ReportTable>? Sections = null);

public record ReportQuery(Guid? HamletId = null, Guid? StreetId = null, DateOnly? From = null, DateOnly? To = null, string? Status = null);

/// <summary>Per-hamlet progress used by the dashboard, report 2 and the choropleth (bản đồ chuyên đề).</summary>
public record HamletStat(Guid? Id, string Name, int Houses, int Households, int Surveyed, int Numbered, int PlateTarget, int PlateInstalled, int Imported, int Created, int Survey, int Approved = 0)
{
    public double SurveyedPct => Houses == 0 ? 0 : Math.Round(Surveyed * 100.0 / Houses, 1);
    public double NumberedPct => Houses == 0 ? 0 : Math.Round(Numbered * 100.0 / Houses, 1);
    public double PlatedPct => PlateTarget == 0 ? 0 : Math.Round(PlateInstalled * 100.0 / PlateTarget, 1);
    /// <summary>§15 tình huống 11: hồ sơ đã phê duyệt / ký duyệt.</summary>
    public double ApprovedPct => Houses == 0 ? 0 : Math.Round(Approved * 100.0 / Houses, 1);
}

public class ReportService(AppDbContext db, FieldService field)
{
    public static readonly string[] Keys = ["houses", "hamlets", "streets", "warnings", "survey", "progress", "deployment"];

    private IQueryable<House> Houses(ReportQuery q)
    {
        var s = db.Houses.AsNoTracking();
        if (q.HamletId is { } hid) s = s.Where(h => h.HamletId == hid);
        if (q.StreetId is { } sid) s = s.Where(h => h.StreetId == sid || h.ParentStreetId == sid);
        return s;
    }

    private static readonly PlateStatus[] PlateTargets = [PlateStatus.Issued, PlateStatus.Installed, PlateStatus.NotInstalled];

    /// <summary>"Đã khảo sát": lập từ khảo sát hiện trường hoặc thuộc một nhiệm vụ khảo sát.</summary>
    private IQueryable<House> Surveyed(IQueryable<House> s) => s.Where(h => h.Source == RecordSource.Survey
        || db.FieldTaskHouses.Any(th => th.HouseId == h.Id && db.FieldTasks.Any(t => t.Id == th.TaskId && t.Campaign!.Type == CampaignType.Survey)));

    public async Task<List<HamletStat>> HamletStatsAsync(ReportQuery q, CancellationToken ct = default)
    {
        var s = Houses(q);
        var agg = await s.GroupBy(h => h.HamletId).Select(g => new
        {
            g.Key,
            Houses = g.Count(),
            Households = g.Sum(h => h.HouseholdCount ?? 0),
            Numbered = g.Count(h => h.NumberStatus == NumberStatus.HasNumber),
            PlateTarget = g.Count(h => h.NeedsPlate || (h.PlateStatus != null && h.PlateStatus != PlateStatus.Revoked)),
            PlateInstalled = g.Count(h => h.PlateStatus == PlateStatus.Installed),
            Imported = g.Count(h => h.Source == RecordSource.InitialImport),
            Created = g.Count(h => h.Source == RecordSource.Created),
            Survey = g.Count(h => h.Source == RecordSource.Survey),
            Approved = g.Count(h => h.ReviewStage == ReviewStage.Approved || h.ReviewStage == ReviewStage.Signed),
        }).ToListAsync(ct);
        var surveyed = await Surveyed(s).GroupBy(h => h.HamletId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key ?? Guid.Empty, x => x.N, ct);
        var hamlets = await db.AdminUnits.AsNoTracking().Where(a => a.Level == AdminLevel.Hamlet).OrderBy(a => a.SortOrder)
            .Select(a => new { a.Id, a.Name }).ToListAsync(ct);
        var rows = hamlets.Where(h => q.HamletId is null || h.Id == q.HamletId).Select(h =>
        {
            var a = agg.FirstOrDefault(x => x.Key == h.Id);
            return new HamletStat(h.Id, h.Name, a?.Houses ?? 0, a?.Households ?? 0, surveyed.GetValueOrDefault(h.Id), a?.Numbered ?? 0, a?.PlateTarget ?? 0,
                a?.PlateInstalled ?? 0, a?.Imported ?? 0, a?.Created ?? 0, a?.Survey ?? 0, a?.Approved ?? 0);
        }).ToList();
        var none = agg.FirstOrDefault(x => x.Key == null);
        if (none is not null)
            rows.Add(new HamletStat(null, "(Chưa xác định khu phố)", none.Houses, none.Households, surveyed.GetValueOrDefault(Guid.Empty), none.Numbered,
                none.PlateTarget, none.PlateInstalled, none.Imported, none.Created, none.Survey, none.Approved));
        return rows;
    }

    private record StreetStat(Guid Id, string Name, string Type, int Houses, int Numbered, int PlateTarget, int PlateInstalled);

    private async Task<List<StreetStat>> StreetStatsAsync(ReportQuery q, CancellationToken ct)
    {
        var agg = await Houses(q).Where(h => h.StreetId != null).GroupBy(h => h.StreetId!.Value).Select(g => new
        {
            g.Key,
            Houses = g.Count(),
            Numbered = g.Count(h => h.NumberStatus == NumberStatus.HasNumber),
            PlateTarget = g.Count(h => h.NeedsPlate || (h.PlateStatus != null && h.PlateStatus != PlateStatus.Revoked)),
            PlateInstalled = g.Count(h => h.PlateStatus == PlateStatus.Installed),
        }).ToListAsync(ct);
        var ids = agg.Select(a => a.Key).ToList();
        var names = await db.Streets.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => new { s.Name, s.Type }, ct);
        return agg.Where(a => names.ContainsKey(a.Key))
            .Select(a => new StreetStat(a.Key, names[a.Key].Name, EnumLabels.Label(names[a.Key].Type), a.Houses, a.Numbered, a.PlateTarget, a.PlateInstalled))
            .OrderByDescending(a => a.Houses).ThenBy(a => a.Name).ToList();
    }

    private static double Pct(int a, int b) => b == 0 ? 0 : Math.Round(a * 100.0 / b, 1);
    private static string Range(ReportQuery q) => q.From is null && q.To is null ? "" : $"Từ {q.From:dd/MM/yyyy} đến {q.To:dd/MM/yyyy}";

    // ---------------- BC-01 dashboard ----------------

    public async Task<object> DashboardAsync(CancellationToken ct = default)
    {
        var q = new ReportQuery();
        var hamlets = await HamletStatsAsync(q, ct);
        var streets = await StreetStatsAsync(q, ct);
        var tasks = await db.FieldTasks.AsNoTracking().GroupBy(t => t.Status).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        var taskTotal = tasks.Sum(t => t.N);
        var taskDone = tasks.Where(t => t.Key == FieldTaskStatus.Completed).Sum(t => t.N);
        var campaigns = await db.Campaigns.AsNoTracking().GroupBy(c => c.Status).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        var plans = await db.NumberingPlans.AsNoTracking().GroupBy(p => p.Status).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        var now = DateTime.UtcNow;
        var dossierProcessing = await db.AdminDossiers.CountAsync(d => d.Status == DossierStatus.Processing, ct);
        var dossierOverdue = await db.AdminDossiers.CountAsync(d => d.Status == DossierStatus.Processing && d.DueDate < now, ct);
        var warnings = await db.RuleWarnings.CountAsync(w => w.Status == WarningStatus.New || w.Status == WarningStatus.Processing, ct);
        var resurvey = await db.Houses.CountAsync(h => h.NeedsResurvey, ct);
        var waitReview = await db.Houses.CountAsync(h => h.ReviewStage == ReviewStage.Proposed || h.ReviewStage == ReviewStage.Checked, ct);
        int Sum(Func<HamletStat, int> f) => hamlets.Sum(f);
        var houses = Sum(h => h.Houses);
        return new
        {
            houses,
            households = Sum(h => h.Households),
            surveyed = Sum(h => h.Surveyed), surveyedPct = Pct(Sum(h => h.Surveyed), houses),
            numbered = Sum(h => h.Numbered), numberedPct = Pct(Sum(h => h.Numbered), houses),
            approved = Sum(h => h.Approved), approvedPct = Pct(Sum(h => h.Approved), houses),
            plateTarget = Sum(h => h.PlateTarget), plateInstalled = Sum(h => h.PlateInstalled), platedPct = Pct(Sum(h => h.PlateInstalled), Sum(h => h.PlateTarget)),
            tasks = new { total = taskTotal, completed = taskDone, pct = Pct(taskDone, taskTotal), byStatus = tasks.ToDictionary(t => t.Key.ToString(), t => t.N) },
            campaigns = new { total = campaigns.Sum(c => c.N), running = campaigns.Where(c => c.Key == CampaignStatus.Running).Sum(c => c.N) },
            plans = new { total = plans.Sum(p => p.N), pending = plans.Where(p => p.Key == PlanStatus.Pending).Sum(p => p.N), approved = plans.Where(p => p.Key == PlanStatus.Approved).Sum(p => p.N) },
            dossiers = new { processing = dossierProcessing, overdue = dossierOverdue },
            warnings, resurvey, waitReview,
            topStreets = streets.Take(10).Select(s => new { s.Id, s.Name, s.Houses, s.Numbered, s.PlateInstalled }),
            hamlets,
            at = now,
        };
    }

    // ---------------- reports ----------------

    public Task<ReportTable> BuildAsync(string key, ReportQuery q, CancellationToken ct = default) => key switch
    {
        "houses" => HouseReportAsync(q, ct),
        "hamlets" => HamletReportAsync(q, ct),
        "streets" => StreetReportAsync(q, ct),
        "warnings" => WarningReportAsync(q, ct),
        "survey" => SurveyReportAsync(q, ct),
        "progress" => ProgressReportAsync(q, ct),
        "deployment" => DeploymentReportAsync(q, ct),
        _ => throw new NotFoundException("Không có báo cáo này"),
    };

    /// <summary>Báo cáo 1: số nhà theo trạng thái × loại số × địa bàn.</summary>
    private async Task<ReportTable> HouseReportAsync(ReportQuery q, CancellationToken ct)
    {
        var agg = await Houses(q).GroupBy(h => new { h.HamletId, h.NumberStatus, h.NumberType }).Select(g => new { g.Key.HamletId, g.Key.NumberStatus, g.Key.NumberType, N = g.Count() }).ToListAsync(ct);
        var hamlets = await db.AdminUnits.AsNoTracking().Where(a => a.Level == AdminLevel.Hamlet).OrderBy(a => a.SortOrder).Select(a => new { a.Id, a.Name }).ToListAsync(ct);
        var combos = (from s in Enum.GetValues<NumberStatus>() from t in Enum.GetValues<NumberType>() select (s, t)).ToList();
        var cols = new List<ReportCol> { new("hamlet", "Khu phố", Width: 22) };
        cols.AddRange(combos.Select(c => new ReportCol($"{c.s}_{c.t}", $"{EnumLabels.Label(c.s)} – {EnumLabels.Label(c.t).ToLowerInvariant()}", "num", 14)));
        cols.Add(new ReportCol("total", "Tổng", "num", 10));
        var units = hamlets.Select(h => ((Guid?)h.Id, h.Name)).ToList();
        if (agg.Any(a => a.HamletId == null)) units.Add((null, "(Chưa xác định)"));
        var rows = new List<object?[]>();
        var ids = new List<string?>();
        foreach (var (id, name) in units.Where(u => q.HamletId is null || u.Item1 == q.HamletId))
        {
            var r = new List<object?> { name };
            r.AddRange(combos.Select(c => (object?)agg.Where(a => a.HamletId == id && a.NumberStatus == c.s && a.NumberType == c.t).Sum(a => a.N)));
            r.Add(agg.Where(a => a.HamletId == id).Sum(a => a.N));
            rows.Add([.. r]);
            ids.Add(id?.ToString());
        }
        var total = new List<object?> { "Tổng cộng" };
        total.AddRange(combos.Select(c => (object?)agg.Where(a => a.NumberStatus == c.s && a.NumberType == c.t).Sum(a => a.N)));
        total.Add(agg.Sum(a => a.N));
        rows.Add([.. total]);
        ids.Add(null);
        return new ReportTable("houses", "Báo cáo số nhà theo trạng thái, loại số và địa bàn", null, cols, rows,
            new ReportChart("bar", 0, Enumerable.Range(1, combos.Count).ToArray(), Stacked: true), ids);
    }

    /// <summary>Báo cáo 2: theo khu phố (kèm bản đồ chuyên đề trên web).</summary>
    private async Task<ReportTable> HamletReportAsync(ReportQuery q, CancellationToken ct)
    {
        var st = await HamletStatsAsync(q, ct);
        var cols = new List<ReportCol>
        {
            new("name", "Khu phố", Width: 22), new("houses", "Số nhà", "num"), new("households", "Số hộ", "num"), new("surveyed", "Đã khảo sát", "num"),
            new("numbered", "Đã đánh số", "num"), new("plated", "Đã gắn biển", "num"), new("surveyedPct", "% khảo sát", "pct"), new("numberedPct", "% đánh số", "pct"), new("platedPct", "% gắn biển", "pct"),
        };
        var rows = st.Select(h => new object?[] { h.Name, h.Houses, h.Households, h.Surveyed, h.Numbered, h.PlateInstalled, h.SurveyedPct, h.NumberedPct, h.PlatedPct }).ToList();
        int S(Func<HamletStat, int> f) => st.Sum(f);
        rows.Add(["Tổng cộng", S(h => h.Houses), S(h => h.Households), S(h => h.Surveyed), S(h => h.Numbered), S(h => h.PlateInstalled),
            Pct(S(h => h.Surveyed), S(h => h.Houses)), Pct(S(h => h.Numbered), S(h => h.Houses)), Pct(S(h => h.PlateInstalled), S(h => h.PlateTarget))]);
        return new ReportTable("hamlets", "Báo cáo theo khu phố", null, cols, rows, new ReportChart("bar", 0, [3, 4, 5]),
            [.. st.Select(h => h.Id?.ToString()), null]);
    }

    /// <summary>Báo cáo 3: theo tuyến đường (web có tìm kiếm + chỉ đường).</summary>
    private async Task<ReportTable> StreetReportAsync(ReportQuery q, CancellationToken ct)
    {
        var st = await StreetStatsAsync(q, ct);
        var cols = new List<ReportCol>
        {
            new("name", "Tuyến", Width: 26), new("type", "Loại", Width: 10), new("houses", "Số nhà", "num"), new("numbered", "Đã có số", "num"),
            new("noNumber", "Chưa có số", "num"), new("plated", "Biển đã gắn", "num"), new("plateLeft", "Chưa gắn biển", "num"),
        };
        var rows = st.Select(s => new object?[] { s.Name, s.Type, s.Houses, s.Numbered, s.Houses - s.Numbered, s.PlateInstalled, s.PlateTarget - s.PlateInstalled }).ToList();
        return new ReportTable("streets", "Báo cáo theo tuyến đường", null, cols, rows, new ReportChart("bar", 0, [3, 4], Stacked: true), st.Select(s => (string?)s.Id.ToString()).ToList());
    }

    /// <summary>Báo cáo 4: trùng số, sai quy tắc (mặc định các cảnh báo chưa xử lý xong).</summary>
    private async Task<ReportTable> WarningReportAsync(ReportQuery q, CancellationToken ct)
    {
        var w = db.RuleWarnings.AsNoTracking();
        w = q.Status is { Length: > 0 } && Enum.TryParse<WarningStatus>(q.Status, out var ws) ? w.Where(x => x.Status == ws)
            : q.Status == "all" ? w : w.Where(x => x.Status == WarningStatus.New || x.Status == WarningStatus.Processing);
        if (q.StreetId is { } sid) w = w.Where(x => x.StreetId == sid);
        var rows = await w.Join(db.Houses, x => x.HouseId, h => h.Id, (x, h) => new { x, h })
            .Where(z => q.HamletId == null || z.h.HamletId == q.HamletId)
            .OrderBy(z => z.x.Type).ThenByDescending(z => z.x.CreatedAt).Take(5000)
            .Select(z => new { z.x.Type, z.x.Status, z.h.Id, z.h.HouseCode, z.h.CurrentNumber, Street = z.h.Street != null ? z.h.Street.Name : z.h.RawStreetName, Hamlet = z.h.Hamlet != null ? z.h.Hamlet.Name : null, z.x.Message, z.x.CreatedAt })
            .ToListAsync(ct);
        var cols = new List<ReportCol>
        {
            new("type", "Loại cảnh báo", Width: 18), new("status", "Trạng thái", Width: 12), new("code", "Mã hồ sơ", Width: 16), new("number", "Số nhà", Width: 8),
            new("street", "Tuyến", Width: 20), new("hamlet", "Khu phố", Width: 12), new("message", "Nội dung", Width: 50), new("at", "Phát hiện", "date", 14),
        };
        var summary = rows.GroupBy(r => r.Type).Select(g => new object?[] { EnumLabels.Label(g.Key), g.Count() }).ToList();
        return new ReportTable("warnings", "Báo cáo trùng số, sai quy tắc", $"{rows.Count} cảnh báo", cols,
            rows.Select(r => new object?[] { EnumLabels.Label(r.Type), EnumLabels.Label(r.Status), r.HouseCode, r.CurrentNumber, r.Street, r.Hamlet, r.Message, r.CreatedAt }).ToList(),
            null, rows.Select(r => (string?)r.Id.ToString()).ToList(),
            [new ReportTable("warnings-by-type", "Theo loại cảnh báo", null, [new("type", "Loại", Width: 22), new("count", "Số lượng", "num")], summary, new ReportChart("pie", 0, [1]))]);
    }

    /// <summary>Báo cáo 5: tiến độ khảo sát theo ngày, nhân viên, khu phố; kế hoạch so với thực hiện (dùng chung KS-05).</summary>
    private async Task<ReportTable> SurveyReportAsync(ReportQuery q, CancellationToken ct)
    {
        var s = await field.StatsAsync(new FieldStatsQuery(CampaignType.Survey, q.From, q.To, q.HamletId), ct);
        List<ReportCol> GroupCols(string first) => [new("name", first, Width: 24), new("actual", "Thực hiện", "num"), new("planned", "Kế hoạch", "num"), new("rate", "% kế hoạch", "pct"), new("passed", "Nghiệm thu đạt", "num"), new("resurvey", "Làm lại", "num")];
        List<object?[]> GroupRows(List<GroupRow> g) => g.Select(r => new object?[] { r.Name, r.Actual, r.Planned, Pct(r.Actual, r.Planned), r.Passed, r.Resurvey }).ToList();
        return new ReportTable("survey", "Báo cáo tiến độ khảo sát", $"Từ {s.From:dd/MM/yyyy} đến {s.To:dd/MM/yyyy} · thực hiện {s.Total} / kế hoạch {s.Planned}",
            [new("date", "Ngày", "date", 14), new("planned", "Kế hoạch", "num"), new("actual", "Thực hiện", "num"), new("ma7", "TB động 7 ngày", "num")],
            s.Days.Select(d => new object?[] { d.Date, d.Planned, d.Actual, Math.Round(d.Ma7, 1) }).ToList(),
            new ReportChart("line", 0, [1, 2, 3]), null,
            [
                new ReportTable("survey-user", "Theo cán bộ", null, GroupCols("Cán bộ"), GroupRows(s.ByUser), new ReportChart("bar", 0, [1, 2])),
                new ReportTable("survey-hamlet", "Theo khu phố", null, GroupCols("Khu phố"), GroupRows(s.ByHamlet), new ReportChart("bar", 0, [1, 2])),
            ]);
    }

    /// <summary>Báo cáo 6: tiến độ đánh số và gắn biển theo khu phố, tuyến.</summary>
    private async Task<ReportTable> ProgressReportAsync(ReportQuery q, CancellationToken ct)
    {
        var hs = await HamletStatsAsync(q, ct);
        var ss = await StreetStatsAsync(q, ct);
        List<ReportCol> Cols(string first) =>
            [new("name", first, Width: 24), new("houses", "Tổng nhà", "num"), new("numbered", "Đã đánh số", "num"), new("numberedPct", "% đánh số", "pct"),
             new("plateTarget", "Biển cần gắn", "num"), new("plated", "Đã gắn", "num"), new("platedPct", "% gắn biển", "pct")];
        return new ReportTable("progress", "Báo cáo tiến độ đánh số và gắn biển", "Theo khu phố", Cols("Khu phố"),
            hs.Select(h => new object?[] { h.Name, h.Houses, h.Numbered, h.NumberedPct, h.PlateTarget, h.PlateInstalled, h.PlatedPct }).ToList(),
            new ReportChart("bar", 0, [3, 6]), hs.Select(h => h.Id?.ToString()).ToList(),
            [new ReportTable("progress-street", "Theo tuyến", null, Cols("Tuyến"),
                ss.Select(s => new object?[] { s.Name, s.Houses, s.Numbered, Pct(s.Numbered, s.Houses), s.PlateTarget, s.PlateInstalled, Pct(s.PlateInstalled, s.PlateTarget) }).ToList(),
                null, ss.Select(s => (string?)s.Id.ToString()).ToList())]);
    }

    /// <summary>BC-02: hồ sơ nhập từ dữ liệu cũ so với hồ sơ tạo mới, theo khu phố và theo thời gian.</summary>
    private async Task<ReportTable> DeploymentReportAsync(ReportQuery q, CancellationToken ct)
    {
        var hs = await HamletStatsAsync(q, ct);
        var s = Houses(q);
        if (q.From is { } f) { var a = f.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(-7); s = s.Where(h => h.CreatedAt >= a); }
        if (q.To is { } t) { var b = t.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddDays(1).AddHours(-7); s = s.Where(h => h.CreatedAt < b); }
        var byMonth = (await s.Select(h => new { h.CreatedAt, h.Source }).ToListAsync(ct))
            .GroupBy(h => h.CreatedAt.AddHours(7).ToString("yyyy-MM")).OrderBy(g => g.Key)
            .Select(g => new object?[] { $"{g.Key[5..]}/{g.Key[..4]}", g.Count(x => x.Source == RecordSource.InitialImport), g.Count(x => x.Source == RecordSource.Created), g.Count(x => x.Source == RecordSource.Survey), g.Count() })
            .ToList();
        var cols = new List<ReportCol>
        {
            new("name", "Khu phố", Width: 22), new("imported", "Nhập từ dữ liệu cũ", "num", 18), new("created", "Tạo mới tại phường", "num", 18),
            new("survey", "Tạo mới từ khảo sát", "num", 18), new("total", "Tổng", "num"), new("newPct", "% tạo mới", "pct"),
        };
        var rows = hs.Select(h => new object?[] { h.Name, h.Imported, h.Created, h.Survey, h.Houses, Pct(h.Created + h.Survey, h.Houses) }).ToList();
        int S(Func<HamletStat, int> f2) => hs.Sum(f2);
        rows.Add(["Tổng cộng", S(h => h.Imported), S(h => h.Created), S(h => h.Survey), S(h => h.Houses), Pct(S(h => h.Created + h.Survey), S(h => h.Houses))]);
        return new ReportTable("deployment", "Báo cáo triển khai: dữ liệu cũ và hồ sơ tạo mới", Range(q), cols, rows, new ReportChart("bar", 0, [1, 2, 3], Stacked: true),
            [.. hs.Select(h => h.Id?.ToString()), null],
            [new ReportTable("deployment-month", "Theo tháng lập hồ sơ", null,
                [new("month", "Tháng", Width: 12), new("imported", "Dữ liệu cũ", "num"), new("created", "Tạo mới tại phường", "num", 18), new("survey", "Từ khảo sát", "num"), new("total", "Tổng", "num")],
                byMonth, new ReportChart("bar", 0, [1, 2, 3], Stacked: true))]);
    }
}
