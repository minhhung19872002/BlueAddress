using BlueAddress.Api.Infrastructure;
using BlueAddress.Application.Common;
using BlueAddress.Application.Settings;
using BlueAddress.Domain;
using BlueAddress.Infrastructure.Export;
using BlueAddress.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BlueAddress.Api.Controllers;

file static class Xlsx
{
    public const string Mime = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public static string Stamp => DateTime.UtcNow.AddHours(7).ToString("yyyyMMdd-HHmm");
}

public class PlateInstallForm
{
    public bool Installed { get; set; }
    public string? Reason { get; set; }
    public double? Lng { get; set; }
    public double? Lat { get; set; }
    public Guid? TaskId { get; set; }
    public Guid? ClientId { get; set; }
    public DateTime? At { get; set; }
    public IFormFile? File { get; set; }
}

/// <summary>BS-01..04 Biển số nhà.</summary>
[ApiController, Route("api/v1/plates")]
public class PlatesController(PlateService svc, ISettingsService settings) : ControllerBase
{
    [HttpGet, HasPermission(Perms.PlateView)]
    public Task<object> List([FromQuery] PlateQuery qp, CancellationToken ct) => svc.ListAsync(qp, ct);

    [HttpGet("{id:guid}"), HasPermission(Perms.PlateView)]
    public Task<object> Get(Guid id, CancellationToken ct) => svc.GetAsync(id, ct);

    [HttpPost, HasPermission(Perms.PlateIssue)]
    public Task<object> Issue(IssuePlateRequest r, CancellationToken ct) => svc.IssueAsync(r, ct);

    /// <summary>BS-02 / DD-08: multipart (ảnh hiện trường tùy chọn). Gửi lại cùng <c>clientId</c> không tạo bản ghi trùng.</summary>
    [HttpPost("{id:guid}/install"), HasPermission(Perms.PlateConfirmInstall), RequestSizeLimit(30_000_000)]
    public Task<object> Install(Guid id, [FromForm] PlateInstallForm f, CancellationToken ct) =>
        svc.InstallAsync(id, new InstallPlateInput(f.Installed, f.Reason, f.Lng, f.Lat, f.TaskId, f.ClientId, f.At), f.File?.OpenReadStream(), ct);

    [HttpPost("{id:guid}/revoke"), HasPermission(Perms.PlateRevoke)]
    public Task<object> Revoke(Guid id, RevokePlateRequest r, CancellationToken ct) => svc.RevokeAsync(id, r, ct);

    [HttpGet("export.xlsx"), HasPermission(Perms.PlateView)]
    public async Task<IActionResult> Export([FromQuery] PlateQuery qp, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var rows = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(svc.Project(svc.Filtered(qp).OrderBy(p => p.PlateNumber).Take(50_000)), ct);
        var cols = new List<ExcelColumn<PlateRow>>
        {
            new("plate", "Số biển", r => r.PlateNumber, 16), new("code", "Mã hồ sơ", r => r.HouseCode, 16), new("street", "Tuyến", r => r.Street, 24),
            new("hamlet", "Khu phố", r => r.Hamlet, 14), new("owner", "Chủ hộ", r => r.OwnerName, 22), new("type", "Hình thức", r => EnumLabels.All["PlateIssueType"].GetValueOrDefault(r.IssueType), 12),
            new("status", "Trạng thái", r => EnumLabels.All["PlateStatus"].GetValueOrDefault(r.Status), 14), new("issued", "Ngày cấp", r => r.IssuedAt, 16),
            new("installed", "Ngày gắn", r => r.InstalledAt, 16), new("reason", "Lý do chưa gắn / thu hồi", r => r.NotInstalledReason ?? r.RevokeReason, 30),
        };
        return File(ExcelExport.Build("BienSo", "DANH SÁCH BIỂN SỐ NHÀ", cols, rows, $"{s.UnitName} — {rows.Count:N0} biển"), Xlsx.Mime, $"bien-so-nha-{Xlsx.Stamp}.xlsx");
    }
}

/// <summary>KS-01 / TC-01 Đợt khảo sát, thi công; phân vùng; kế hoạch theo ngày.</summary>
[ApiController, Route("api/v1/campaigns")]
public class CampaignsController(FieldService svc) : ControllerBase
{

    [HttpGet, HasPermission(Perms.SurveyCampaignManage, Perms.SurveyTaskAssign, Perms.SurveyAccept, Perms.InstallCampaignManage, Perms.InstallAccept, Perms.ReportView)]
    public Task<object> List([FromQuery] CampaignType? type, CancellationToken ct) => svc.ListCampaignsAsync(type, ct);

    [HttpGet("{id:guid}"), HasPermission(Perms.SurveyCampaignManage, Perms.SurveyTaskAssign, Perms.SurveyAccept, Perms.InstallCampaignManage, Perms.InstallAccept, Perms.ReportView)]
    public Task<object> Get(Guid id, CancellationToken ct) => svc.GetCampaignAsync(id, ct);

    [HttpPost, HasPermission(Perms.SurveyCampaignManage, Perms.InstallCampaignManage)]
    public Task<object> Create(CampaignInput i, CancellationToken ct) => svc.SaveCampaignAsync(null, i, ct);

    [HttpPut("{id:guid}"), HasPermission(Perms.SurveyCampaignManage, Perms.InstallCampaignManage)]
    public Task<object> Update(Guid id, CampaignInput i, CancellationToken ct) => svc.SaveCampaignAsync(id, i, ct);

    [HttpDelete("{id:guid}"), HasPermission(Perms.SurveyCampaignManage, Perms.InstallCampaignManage)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) { await svc.DeleteCampaignAsync(id, ct); return NoContent(); }

    [HttpPost("{id:guid}/zones"), HasPermission(Perms.SurveyCampaignManage, Perms.InstallCampaignManage)]
    public Task<object> AddZone(Guid id, ZoneInput i, CancellationToken ct) => svc.SaveZoneAsync(id, null, i, ct);

    [HttpPut("{id:guid}/zones/{zoneId:guid}"), HasPermission(Perms.SurveyCampaignManage, Perms.InstallCampaignManage)]
    public Task<object> UpdateZone(Guid id, Guid zoneId, ZoneInput i, CancellationToken ct) => svc.SaveZoneAsync(id, zoneId, i, ct);

    [HttpDelete("{id:guid}/zones/{zoneId:guid}"), HasPermission(Perms.SurveyCampaignManage, Perms.InstallCampaignManage)]
    public async Task<IActionResult> DeleteZone(Guid id, Guid zoneId, CancellationToken ct) { await svc.DeleteZoneAsync(id, zoneId, ct); return NoContent(); }

    [HttpPost("streets-in-polygon"), HasPermission(Perms.SurveyCampaignManage, Perms.InstallCampaignManage)]
    public Task<object> StreetsInPolygon(List<double[]> polygon, CancellationToken ct) => svc.StreetsInPolygonAsync(polygon, ct);

    [HttpPut("{id:guid}/daily-plans"), HasPermission(Perms.SurveyCampaignManage, Perms.InstallCampaignManage)]
    public async Task<IActionResult> DailyPlans(Guid id, List<DailyPlanInput> plans, CancellationToken ct) { await svc.SaveDailyPlansAsync(id, plans, ct); return NoContent(); }

    [HttpGet("assignees"), HasPermission(Perms.SurveyTaskAssign, Perms.InstallCampaignManage)]
    public Task<object> Assignees([FromQuery] CampaignType type, CancellationToken ct) => svc.AssigneesAsync(type, ct);
}

/// <summary>KS-02..04 / TC-02..03 / DD-04 nhiệm vụ hiện trường.</summary>
[ApiController, Route("api/v1/tasks"), Authorize]
public class TasksController(FieldService svc) : ControllerBase
{
    [HttpGet]
    public Task<List<FieldService.TaskRow>> List([FromQuery] TaskQuery qp, CancellationToken ct) => svc.ListTasksAsync(qp, ct);

    [HttpGet("{id:guid}")]
    public Task<object> Get(Guid id, CancellationToken ct) => svc.GetTaskAsync(id, ct);

    [HttpPost, HasPermission(Perms.SurveyTaskAssign, Perms.InstallCampaignManage)]
    public Task<object> Create(TaskInput i, CancellationToken ct) => svc.CreateTaskAsync(i, ct);

    [HttpPut("{id:guid}"), HasPermission(Perms.SurveyTaskAssign, Perms.InstallCampaignManage)]
    public async Task<IActionResult> Update(Guid id, TaskInput i, CancellationToken ct) { await svc.UpdateTaskAsync(id, i, ct); return NoContent(); }

    [HttpDelete("{id:guid}"), HasPermission(Perms.SurveyTaskAssign, Perms.InstallCampaignManage)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) { await svc.DeleteTaskAsync(id, ct); return NoContent(); }

    [HttpPost("{id:guid}/start"), HasPermission(Perms.SurveyTaskExecute, Perms.InstallTaskExecute)]
    public async Task<IActionResult> Start(Guid id, CancellationToken ct) { await svc.StartAsync(id, ct); return NoContent(); }

    [HttpPost("{id:guid}/submit"), HasPermission(Perms.SurveyTaskExecute, Perms.InstallTaskExecute)]
    public async Task<IActionResult> Submit(Guid id, ReasonInput r, CancellationToken ct) { await svc.SubmitAsync(id, r, ct); return NoContent(); }

    [HttpPost("{id:guid}/issue"), HasPermission(Perms.SurveyTaskExecute, Perms.InstallTaskExecute)]
    public async Task<IActionResult> Issue(Guid id, ReasonInput r, CancellationToken ct) { await svc.ReportIssueAsync(id, r, ct); return NoContent(); }

    [HttpPost("{id:guid}/review"), HasPermission(Perms.SurveyAccept, Perms.InstallAccept)]
    public Task<object> Review(Guid id, ReviewInput r, CancellationToken ct) => svc.ReviewAsync(id, r, ct);

    [HttpPost("{id:guid}/complete"), HasPermission(Perms.SurveyAccept, Perms.InstallAccept)]
    public async Task<IActionResult> Complete(Guid id, CancellationToken ct) { await svc.CompleteAsync(id, ct); return NoContent(); }

    [HttpPost("{id:guid}/redo"), HasPermission(Perms.SurveyAccept, Perms.InstallAccept)]
    public async Task<IActionResult> Redo(Guid id, ReasonInput r, CancellationToken ct) { await svc.RedoAsync(id, r, ct); return NoContent(); }
}

/// <summary>KS-05 / TC thống kê và xuất Excel 3 mẫu.</summary>
[ApiController, Route("api/v1/field-stats"), Authorize]
public class FieldStatsController(FieldService svc, ISettingsService settings) : ControllerBase
{
    [HttpGet]
    public Task<FieldStats> Get([FromQuery] FieldStatsQuery qp, CancellationToken ct) => svc.StatsAsync(qp, ct);

    /// <summary>template = summary | hamlet | detail.</summary>
    [HttpGet("export.xlsx")]
    public async Task<IActionResult> Export([FromQuery] FieldStatsQuery qp, [FromQuery] string template = "summary", CancellationToken ct = default)
    {
        var s = await settings.GetAsync(ct);
        var st = await svc.StatsAsync(qp, ct);
        var what = qp.Type == CampaignType.Survey ? "KHẢO SÁT" : "GẮN BIỂN";
        var unit = qp.Type == CampaignType.Survey ? "Số nhà khảo sát" : "Số biển đã gắn";
        var sub = $"{s.UnitName} — từ {st.From:dd/MM/yyyy} đến {st.To:dd/MM/yyyy}";
        byte[] bytes;
        switch (template)
        {
            case "hamlet":
                bytes = ExcelExport.Build("TheoKhuPho", $"THỐNG KÊ {what} THEO ẤP / KHU PHỐ", new List<ExcelColumn<GroupRow>>
                {
                    new("name", "Ấp / khu phố", r => r.Name, 24), new("actual", unit, r => r.Actual, 16), new("plan", "Kế hoạch", r => r.Planned, 12),
                    new("rate", "Đạt kế hoạch (%)", r => r.Planned > 0 ? Math.Round(r.Actual * 100.0 / r.Planned, 1) : (double?)null, 14),
                    new("passed", "Nghiệm thu đạt", r => r.Passed, 14), new("redo", "Làm lại", r => r.Resurvey, 12),
                }, st.ByHamlet, sub);
                break;
            case "detail":
                var rows = await svc.DetailAsync(qp, ct);
                bytes = ExcelExport.Build("ChiTiet", $"CHI TIẾT {what} TỪNG HỘ", new List<ExcelColumn<DetailRow>>
                {
                    new("code", "Mã hồ sơ", r => r.HouseCode, 16), new("num", "Số nhà", r => r.Number, 10), new("street", "Tuyến", r => r.Street, 24),
                    new("hamlet", "Khu phố", r => r.Hamlet, 14), new("owner", "Chủ hộ", r => r.Owner, 22), new("addr", "Địa chỉ", r => r.Address, 40),
                    new("at", "Thời điểm", r => r.At, 16), new("by", "Cán bộ", r => r.By, 20), new("res", "Nghiệm thu", r => r.Result, 16),
                    new("note", "Ghi chú nghiệm thu", r => r.Note, 28), new("acc", "Sai số GPS (m)", r => r.AccuracyM, 12),
                }, rows, sub);
                break;
            default:
                bytes = ExcelExport.Build("TongHop", $"TỔNG HỢP {what}", new List<ExcelColumn<DayPoint>>
                {
                    new("date", "Ngày", r => r.Date, 14), new("actual", unit, r => r.Actual, 16), new("plan", "Kế hoạch", r => r.Planned, 12),
                    new("ma7", "Trung bình 7 ngày", r => r.Ma7, 16),
                }, st.Days, $"{sub} — tổng {st.Total:N0}, kế hoạch {st.Planned:N0}, đạt {st.Passed:N0}, làm lại {st.Resurvey:N0}");
                break;
        }
        var name = template switch { "hamlet" => "theo-khu-pho", "detail" => "chi-tiet", _ => "tong-hop" };
        return File(bytes, Xlsx.Mime, $"{(qp.Type == CampaignType.Survey ? "khao-sat" : "gan-bien")}-{name}-{Xlsx.Stamp}.xlsx");
    }
}
