using System.Text.Json;
using BlueAddress.Api.Infrastructure;
using BlueAddress.Application.Common;
using BlueAddress.Application.Features.Houses;
using BlueAddress.Application.Settings;
using BlueAddress.Domain;
using BlueAddress.Infrastructure.Export;
using BlueAddress.Infrastructure.Persistence;
using BlueAddress.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Features;
using NetTopologySuite.IO.Converters;

namespace BlueAddress.Api.Controllers;

public class HouseListQuery : HouseFilter
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
    public string? Sort { get; set; }
    public string? Order { get; set; }
    public string? Columns { get; set; }
}

public record IdsReason(List<Guid> Ids, string? Reason);
public record ReviewRequest(List<Guid> Ids, ReviewAction Action, string? Reason);
public record ReviewByFilterRequest(HouseFilter Filter, ReviewAction Action, string? Reason);
public record MoveRequest(double Lng, double Lat, double? Accuracy, LocationSource? Source);
public record CheckNumberRequest(Guid? HouseId, Guid StreetId, string Number, Parity? Side, double? Lng, double? Lat);
public record SuggestRequest(Guid? StreetId, double? Lng, double? Lat, Parity? Side);
public record LabelsRequest(List<Guid> Ids, float? WidthMm, float? HeightMm);

/// <summary>Phân hệ Hồ sơ số nhà (HS-01 … HS-10).</summary>
[ApiController, Route("api/v1/houses")]
public class HousesController(HouseService houses, HouseQueryService query, HouseReviewService review, NumberSuggestService suggest,
    PhotoService photos, IFileStorage storage, ISettingsService settings, ICurrentUser me, AppDbContext db, INotifier notifier) : ControllerBase
{
    /// <summary>HS-01 Danh sách hồ sơ — phân trang phía máy chủ, sắp xếp, lọc đa điều kiện, tìm kiếm.</summary>
    [HttpGet, HasPermission(Perms.HouseView)]
    public async Task<object> List([FromQuery] HouseListQuery listQuery, CancellationToken ct)
    {
        var src = query.Query(listQuery);
        var total = await src.CountAsync(ct);
        var size = Math.Clamp(listQuery.PageSize, 1, 500);
        var page = Math.Max(1, listQuery.Page);
        var desc = listQuery.Order is "desc" or "descend";
        var rows = await query.Rows(query.Sort(src, listQuery.Sort, desc).Skip((page - 1) * size).Take(size)).ToListAsync(ct);
        var showPii = me.Has(Perms.HouseViewPii);
        return new
        {
            Items = rows.Select(r => Project(r, showPii)),
            Total = total, Page = page, PageSize = size,
        };
    }

    private object Project(HouseRow r, bool showPii)
    {
        var id = query.Decrypt(r.OwnerIdNumberEnc); var ph = query.Decrypt(r.OwnerPhoneEnc);
        return new
        {
            r.Id, r.HouseCode, r.CurrentNumber, r.Street, r.StreetId, r.Hamlet, r.HamletId, r.NewAddress, r.OldAddress, r.OwnerName, r.RepresentativeName,
            OwnerIdNumber = VnText.MaskId(id), OwnerPhone = VnText.MaskPhone(ph), // full values only via /pii (audited)
            NumberStatus = r.NumberStatus.ToString(), NumberType = r.NumberType.ToString(), PositionType = r.PositionType.ToString(), Side = r.Side?.ToString(),
            ReviewStage = r.ReviewStage.ToString(), Source = r.Source.ToString(), PlateStatus = r.PlateStatus?.ToString(), r.NeedsResurvey, r.HasRuleWarning,
            r.StatusName, r.StatusColor, r.Lng, r.Lat, r.ChainageM, r.CreatedAt, r.UpdatedAt, r.BuildingType, r.Floors, r.HouseholdCount, r.SubmittedAt, r.ResurveyReason,
        };
    }

    /// <summary>BD-01/BD-04 Lớp điểm nhà cho bản đồ (GeoJSON gọn, màu theo trạng thái, dùng cùng bộ lọc với danh sách). Client gom cụm.</summary>
    [HttpGet("map"), HasPermission(Perms.HouseView)]
    public async Task<IActionResult> MapLayer([FromQuery] HouseFilter f, CancellationToken ct)
    {
        var rows = await query.Query(f).Where(h => h.Location != null)
            .Select(h => new { h.Id, h.CurrentNumber, h.HouseCode, X = h.Location!.X, Y = h.Location.Y, h.NumberStatus, h.ReviewStage, h.PlateStatus, h.NeedsResurvey, h.HasRuleWarning,
                Color = h.Status != null ? h.Status.ColorHex : null, Street = h.Street != null ? h.Street.Name : h.RawStreetName, h.OwnerName })
            .Take(50_000).ToListAsync(ct);
        var sb = new System.Text.StringBuilder(rows.Count * 220);
        sb.Append("{\"type\":\"FeatureCollection\",\"features\":[");
        var opts = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            if (i > 0) sb.Append(',');
            sb.Append("{\"type\":\"Feature\",\"geometry\":{\"type\":\"Point\",\"coordinates\":[")
              .Append(r.X.ToString("0.0000000", System.Globalization.CultureInfo.InvariantCulture)).Append(',')
              .Append(r.Y.ToString("0.0000000", System.Globalization.CultureInfo.InvariantCulture)).Append("]},\"properties\":");
            sb.Append(JsonSerializer.Serialize(new
            {
                id = r.Id, n = r.CurrentNumber, code = r.HouseCode, st = r.NumberStatus.ToString(), rv = r.ReviewStage.ToString(), pl = r.PlateStatus?.ToString(),
                rs = r.NeedsResurvey, w = r.HasRuleWarning, c = r.Color ?? "#8c8c8c", s = r.Street, o = r.OwnerName,
            }, opts));
            sb.Append('}');
        }
        sb.Append("]}");
        return Content(sb.ToString(), "application/geo+json; charset=utf-8");
    }

    /// <summary>HS-01 Thanh chỉ số tổng hợp.</summary>
    [HttpGet("kpis"), HasPermission(Perms.HouseView)]
    public Task<object> Kpis([FromQuery] HouseFilter f, CancellationToken ct) => query.KpisAsync(f, ct);

    [HttpGet("{id:guid}"), HasPermission(Perms.HouseView)]
    public Task<object> Get(Guid id, CancellationToken ct) => houses.GetAsync(id, ct);

    /// <summary>Tra cứu theo mã QR (DD-07 quét mã trên biển/tem).</summary>
    [HttpGet("by-qr/{token}"), HasPermission(Perms.HouseView)]
    public async Task<object> ByQr(string token, CancellationToken ct)
    {
        var t = token.Contains("/q/") ? token[(token.LastIndexOf("/q/", StringComparison.Ordinal) + 3)..] : token;
        var id = await db.Houses.Where(h => h.QrToken == t || h.HouseCode == t).Select(h => (Guid?)h.Id).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Không tìm thấy hồ sơ cho mã QR này");
        return await houses.GetAsync(id, ct);
    }

    /// <summary>Xem CCCD/SĐT đầy đủ (ghi nhật ký).</summary>
    [HttpGet("{id:guid}/pii"), HasPermission(Perms.HouseViewPii)]
    public Task<object> Pii(Guid id, CancellationToken ct) => houses.GetPiiAsync(id, ct);

    /// <summary>HS-02 Lập hồ sơ. Header Idempotency-Key (UUID) được hỗ trợ cho đồng bộ ngoại tuyến.</summary>
    [HttpPost, HasPermission(Perms.HouseCreate)]
    public Task<SaveResult> Create(HouseInput input, CancellationToken ct)
    {
        if (input.Id is null && Guid.TryParse(Request.Headers["Idempotency-Key"], out var key)) input.Id = key;
        return houses.CreateAsync(input, ct);
    }

    /// <summary>HS-02 Cập nhật hồ sơ (kiểm tra xmin → 409 kèm dữ liệu hiện tại).</summary>
    [HttpPut("{id:guid}"), HasPermission(Perms.HouseUpdate, Perms.SurveyTaskExecute)]
    public Task<SaveResult> Update(Guid id, HouseInput input, CancellationToken ct) => houses.UpdateAsync(id, input, ct);

    /// <summary>HS-05 Kéo thả điểm trên bản đồ.</summary>
    [HttpPut("{id:guid}/location"), HasPermission(Perms.HouseLocationEdit)]
    public Task<SaveResult> Move(Guid id, MoveRequest r, CancellationToken ct) => houses.MoveAsync(id, r.Lng, r.Lat, r.Accuracy, r.Source ?? LocationSource.Map, ct);

    /// <summary>HS-02 Xóa nhiều hồ sơ (có lý do).</summary>
    [HttpPost("delete"), HasPermission(Perms.HouseDelete)]
    public async Task<object> DeleteMany(IdsReason r, CancellationToken ct) => new { deleted = await houses.DeleteManyAsync(r.Ids, r.Reason ?? "", ct) };

    /// <summary>Cảnh báo trùng số / sai chẵn lẻ ngay khi gõ (Nhóm 4, tình huống 9).</summary>
    [HttpPost("check-number"), HasPermission(Perms.HouseView)]
    public Task<List<HouseWarning>> CheckNumber(CheckNumberRequest r, CancellationToken ct) => houses.CheckNumberAsync(r.HouseId, r.StreetId, r.Number, r.Side, r.Lng, r.Lat, ct);

    /// <summary>§9 Gợi ý số nhà cho nhà mới / nhà xen giữa (tình huống 14).</summary>
    [HttpPost("{id:guid}/suggest-number"), HasPermission(Perms.HouseView)]
    public Task<object> Suggest(Guid id, [FromBody] SuggestRequest? r, CancellationToken ct) => suggest.SuggestAsync(id, r?.StreetId, r?.Lng, r?.Lat, r?.Side, ct);

    /// <summary>Gợi ý số cho nhà chưa lưu (form lập mới).</summary>
    [HttpPost("suggest-number"), HasPermission(Perms.HouseView)]
    public Task<object> SuggestNew(SuggestRequest r, CancellationToken ct) => suggest.SuggestAsync(null, r.StreetId, r.Lng, r.Lat, r.Side, ct);

    /// <summary>HS-06 Lịch sử thay đổi.</summary>
    [HttpGet("{id:guid}/history"), HasPermission(Perms.HouseView)]
    public Task<object> History(Guid id, CancellationToken ct) => houses.HistoryAsync(id, ct);

    /// <summary>HS-07 Chuyển giai đoạn duyệt (một hoặc nhiều hồ sơ).</summary>
    [HttpPost("review"), Authorize]
    public async Task<object> Review(ReviewRequest r, CancellationToken ct) => new { updated = await review.ApplyAsync(r.Ids, r.Action, r.Reason, ct) };

    /// <summary>HS-07 Duyệt hàng loạt theo danh sách đã lọc.</summary>
    [HttpPost("review-by-filter"), Authorize]
    public async Task<object> ReviewByFilter(ReviewByFilterRequest r, CancellationToken ct)
    {
        var ids = await query.Query(r.Filter).Select(h => h.Id).Take(5000).ToListAsync(ct);
        return new { updated = ids.Count == 0 ? 0 : await review.ApplyAsync(ids, r.Action, r.Reason, ct) };
    }

    /// <summary>HS-10 Đánh dấu khảo sát lại.</summary>
    [HttpPost("mark-resurvey"), HasPermission(Perms.HouseMarkResurvey)]
    public async Task<object> MarkResurvey(IdsReason r, CancellationToken ct) => new { updated = await review.MarkResurveyAsync(r.Ids, r.Reason ?? "", ct) };

    // ---------- Photos (HS-04) ----------

    [HttpPost("{id:guid}/photos"), HasPermission(Perms.HousePhotoAdd), RequestSizeLimit(30_000_000)]
    public async Task<object> AddPhoto(Guid id, [FromForm] IFormFile file, [FromForm] PhotoType photoType, [FromForm] Guid? clientId,
        [FromForm] double? lng, [FromForm] double? lat, [FromForm] DateTime? takenAt, CancellationToken ct)
    {
        if (clientId is null && Guid.TryParse(Request.Headers["Idempotency-Key"], out var key)) clientId = key;
        var p = await photos.AddAsync(id, photoType, file.OpenReadStream(), clientId, lng, lat, takenAt, ct);
        return new { p.Id, PhotoType = p.PhotoType.ToString(), p.Width, p.Height, Lng = p.Location?.X, Lat = p.Location?.Y, p.TakenAt };
    }

    [HttpDelete("photos/{photoId:guid}"), HasPermission(Perms.HousePhotoDelete)]
    public async Task<IActionResult> DeletePhoto(Guid photoId, CancellationToken ct) { await photos.DeleteAsync(photoId, ct); return NoContent(); }

    [HttpGet("photos/{photoId:guid}"), HasPermission(Perms.HouseView)]
    public async Task<IActionResult> Photo(Guid photoId, [FromQuery] bool thumb = false, CancellationToken ct = default)
    {
        var p = await db.HousePhotos.AsNoTracking().FirstOrDefaultAsync(x => x.Id == photoId, ct) ?? throw new NotFoundException();
        if (!await db.Houses.AnyAsync(h => h.Id == p.HouseId, ct)) throw new NotFoundException();
        Response.Headers.CacheControl = "private, max-age=86400";
        return File(await storage.GetAsync(thumb ? p.ThumbnailKey ?? p.ObjectKey : p.ObjectKey, ct), "image/jpeg");
    }

    // ---------- QR (HS-08) ----------

    [HttpGet("{id:guid}/qr.png"), HasPermission(Perms.HouseView)]
    public async Task<IActionResult> Qr(Guid id, CancellationToken ct)
    {
        var token = await db.Houses.Where(h => h.Id == id).Select(h => h.QrToken).FirstOrDefaultAsync(ct) ?? throw new NotFoundException();
        var s = await settings.GetAsync(ct);
        return File(QrPrint.Png($"{s.PortalUrl.TrimEnd('/')}/q/{token}"), "image/png");
    }

    /// <summary>In tem QR nhiều hồ sơ (PDF khổ tem, nhiều tem/trang A4).</summary>
    [HttpPost("qr-labels"), HasPermission(Perms.HouseQrPrint)]
    public async Task<IActionResult> Labels(LabelsRequest r, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var labels = await LabelData(r.Ids, s, ct);
        var logo = await LogoBytes(s, ct);
        return File(QrPrint.Labels(labels, s.UnitName, logo, r.WidthMm ?? (float)s.QrLabelSizeMm[0], r.HeightMm ?? (float)s.QrLabelSizeMm[1]), "application/pdf", "tem-qr.pdf");
    }

    /// <summary>Mẫu biển số nhà có QR (gửi đơn vị sản xuất biển).</summary>
    [HttpPost("plate-designs"), HasPermission(Perms.HouseQrPrint)]
    public async Task<IActionResult> PlateDesigns(LabelsRequest r, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        return File(QrPrint.PlateDesigns(await LabelData(r.Ids, s, ct), r.WidthMm ?? 300, r.HeightMm ?? 200), "application/pdf", "mau-bien-so-nha.pdf");
    }

    private async Task<List<QrLabel>> LabelData(List<Guid> ids, AppSettings s, CancellationToken ct)
    {
        if (ids.Count == 0 || ids.Count > 2000) throw new BusinessException("VALIDATION", "Chọn từ 1 đến 2000 hồ sơ");
        var rows = await db.Houses.AsNoTracking().Where(h => ids.Contains(h.Id)).OrderBy(h => h.Street!.Name).ThenBy(h => h.MainNumber)
            .Select(h => new { h.HouseCode, h.CurrentNumber, Street = h.Street != null ? h.Street.Name : h.RawStreetName, Hamlet = h.Hamlet != null ? h.Hamlet.Name : "", h.QrToken }).ToListAsync(ct);
        return rows.Select(x => new QrLabel(x.HouseCode, x.CurrentNumber ?? "", x.Street ?? "", x.Hamlet ?? "", $"{s.PortalUrl.TrimEnd('/')}/q/{x.QrToken}")).ToList();
    }

    private async Task<byte[]?> LogoBytes(AppSettings s, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(s.LogoUrl) || !s.LogoUrl.Contains("branding/") || s.LogoUrl.EndsWith(".svg")) return null;
        try { var st = await storage.GetAsync("branding/" + Path.GetFileName(s.LogoUrl), ct); using var ms = new MemoryStream(); await st.CopyToAsync(ms, ct); return ms.ToArray(); }
        catch { return null; }
    }

    // ---------- Export (HS-09) ----------

    /// <summary>HS-09 Xuất Excel theo đúng bộ lọc đang áp dụng, chọn cột; CCCD/SĐT bị che nếu không có quyền xem PII.</summary>
    [HttpGet("export"), HasPermission(Perms.HouseExport)]
    public async Task<IActionResult> Export([FromQuery] HouseListQuery listQuery, CancellationToken ct)
    {
        var src = query.Query(listQuery);
        var count = await src.CountAsync(ct);
        if (count > 100_000) throw new BusinessException("EXPORT_TOO_LARGE", "Tối đa 100.000 dòng mỗi lần xuất. Vui lòng thu hẹp bộ lọc.");
        var rows = await query.Rows(query.Sort(src, listQuery.Sort ?? "street", false)).ToListAsync(ct);
        var showPii = me.Has(Perms.HouseViewPii);
        var cols = ExcelExport.Pick(Columns(showPii), listQuery.Columns);
        var s = await settings.GetAsync(ct);
        db.AuditLogs.Add(new AuditLog { At = DateTime.UtcNow, UserId = me.UserId, Username = me.Username, Ip = me.Ip, EntityType = nameof(House), Action = "Export", Summary = $"Xuất Excel {rows.Count} hồ sơ" });
        await db.SaveChangesAsync(ct);
        var bytes = ExcelExport.Build("HoSoSoNha", "DANH SÁCH HỒ SƠ SỐ NHÀ", cols, rows, $"{s.UnitName} — xuất ngày {DateTime.UtcNow.AddHours(7):dd/MM/yyyy HH:mm} — {rows.Count:N0} hồ sơ");
        return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"ho-so-so-nha-{DateTime.UtcNow.AddHours(7):yyyyMMdd-HHmm}.xlsx");
    }

    private IEnumerable<ExcelColumn<HouseRow>> Columns(bool showPii) =>
    [
        new("houseCode", "Mã định danh", r => r.HouseCode, 16),
        new("currentNumber", "Số nhà", r => r.CurrentNumber, 10),
        new("street", "Tuyến đường", r => r.Street, 24),
        new("hamlet", "Khu phố", r => r.Hamlet, 14),
        new("newAddress", "Địa chỉ mới", r => r.NewAddress, 45),
        new("oldAddress", "Địa chỉ cũ", r => r.OldAddress, 40),
        new("ownerName", "Chủ hộ", r => r.OwnerName, 24),
        new("representativeName", "Người đại diện", r => r.RepresentativeName, 22),
        new("ownerIdNumber", "CCCD", r => showPii ? query.Decrypt(r.OwnerIdNumberEnc) : VnText.MaskId(query.Decrypt(r.OwnerIdNumberEnc)), 16),
        new("ownerPhone", "Điện thoại", r => showPii ? query.Decrypt(r.OwnerPhoneEnc) : VnText.MaskPhone(query.Decrypt(r.OwnerPhoneEnc)), 14),
        new("numberStatus", "Trạng thái số nhà", r => EnumLabels.Label(r.NumberStatus), 16),
        new("numberType", "Loại số", r => EnumLabels.Label(r.NumberType), 8),
        new("positionType", "Vị trí", r => EnumLabels.Label(r.PositionType), 12),
        new("side", "Phía", r => r.Side is { } p ? EnumLabels.Label(p) : null, 8),
        new("reviewStage", "Giai đoạn duyệt", r => EnumLabels.Label(r.ReviewStage), 14),
        new("source", "Nguồn gốc", r => EnumLabels.Label(r.Source), 14),
        new("plateStatus", "Tình trạng biển", r => r.PlateStatus is { } p ? EnumLabels.Label(p) : "Chưa cấp", 14),
        new("needsResurvey", "Cần khảo sát lại", r => r.NeedsResurvey, 10),
        new("buildingType", "Loại công trình", r => r.BuildingType, 18),
        new("floors", "Số tầng", r => r.Floors, 8),
        new("householdCount", "Số hộ", r => r.HouseholdCount, 8),
        new("lng", "Kinh độ", r => r.Lng, 12),
        new("lat", "Vĩ độ", r => r.Lat, 12),
        new("chainage", "Cách điểm đầu tuyến (m)", r => r.ChainageM, 12),
        new("createdAt", "Ngày tạo", r => r.CreatedAt, 16),
        new("notes", "Ghi chú", r => r.Notes, 30),
    ];

    /// <summary>Tình huống 12: xuất lớp bản đồ nhà ra GeoJSON theo bộ lọc (không chứa CCCD/SĐT).</summary>
    [HttpGet("export.geojson"), HasPermission(Perms.HouseExport)]
    public async Task<IActionResult> ExportGeoJson([FromQuery] HouseFilter f, CancellationToken ct)
    {
        var rows = await query.Rows(query.Query(f).Where(h => h.Location != null)).Take(100_000).ToListAsync(ct);
        var fc = new FeatureCollection();
        var gf = Application.Numbering.GeoMath.Factory;
        foreach (var r in rows)
            fc.Add(new Feature(gf.CreatePoint(new NetTopologySuite.Geometries.Coordinate(r.Lng!.Value, r.Lat!.Value)), new AttributesTable
            {
                { "id", r.Id.ToString() }, { "houseCode", r.HouseCode }, { "number", r.CurrentNumber }, { "street", r.Street }, { "hamlet", r.Hamlet },
                { "address", r.NewAddress }, { "oldAddress", r.OldAddress }, { "numberStatus", EnumLabels.Label(r.NumberStatus) }, { "reviewStage", EnumLabels.Label(r.ReviewStage) },
                { "plateStatus", r.PlateStatus is { } p ? EnumLabels.Label(p) : null }, { "color", r.StatusColor },
            }));
        db.AuditLogs.Add(new AuditLog { At = DateTime.UtcNow, UserId = me.UserId, Username = me.Username, Ip = me.Ip, EntityType = nameof(House), Action = "Export", Summary = $"Xuất GeoJSON {rows.Count} điểm nhà" });
        await db.SaveChangesAsync(ct);
        var json = JsonSerializer.Serialize(fc, new JsonSerializerOptions { Converters = { new GeoJsonConverterFactory() }, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        return File(System.Text.Encoding.UTF8.GetBytes(json), "application/geo+json", $"lop-nha-{DateTime.UtcNow.AddHours(7):yyyyMMdd-HHmm}.geojson");
    }
}
