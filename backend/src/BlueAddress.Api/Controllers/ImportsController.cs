using BlueAddress.Api.Infrastructure;
using BlueAddress.Domain;
using BlueAddress.Infrastructure.Import;
using Microsoft.AspNetCore.Mvc;

namespace BlueAddress.Api.Controllers;

public record ImportValidateRequest(Dictionary<string, string> Mapping, ImportOptions? Options);
public record ImportUndoRequest(string Reason, bool Force = false);
public record ReconcileRequest(List<string> Names, Guid StreetId);

/// <summary>DM-06 Nhập dữ liệu ban đầu (wizard) và DM-03 đối soát tên đường.</summary>
[ApiController, Route("api/v1/imports")]
public class ImportsController(ImportService svc) : ControllerBase
{
    [HttpGet, HasPermission(Perms.CatalogImport)]
    public Task<object> List(CancellationToken ct) => svc.ListAsync(ct);

    [HttpGet("fields"), HasPermission(Perms.CatalogImport)]
    public object Fields() => ImportService.Fields;

    /// <summary>Bước 1: tải tệp (.xlsx/.csv/.geojson), trả về cột, 20 dòng mẫu và ghép cột tự động.</summary>
    [HttpPost, HasPermission(Perms.CatalogImport), RequestSizeLimit(60_000_000)]
    public Task<object> Upload(IFormFile file, [FromQuery] string? sheet, CancellationToken ct) => svc.UploadAsync(file.FileName, file.OpenReadStream(), sheet, ct);

    /// <summary>Bước 2-3: ghép cột + kiểm tra từng dòng.</summary>
    [HttpPost("{id:guid}/validate"), HasPermission(Perms.CatalogImport)]
    public Task<object> Validate(Guid id, ImportValidateRequest req, CancellationToken ct) => svc.ValidateAsync(id, req.Mapping, req.Options ?? new(), ct);

    /// <summary>Bước 4: nhập các dòng hợp lệ (kể cả dòng cảnh báo); dòng lỗi ghi ra tệp lỗi.</summary>
    [HttpPost("{id:guid}/commit"), HasPermission(Perms.CatalogImport)]
    public Task<object> Commit(Guid id, CancellationToken ct) => svc.CommitAsync(id, ct);

    [HttpGet("{id:guid}/errors.xlsx"), HasPermission(Perms.CatalogImport)]
    public async Task<IActionResult> Errors(Guid id, CancellationToken ct)
    {
        var (s, name) = await svc.ErrorFileAsync(id, ct);
        return File(s, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name);
    }

    /// <summary>Hoàn tác cả lô (xóa mềm mọi hồ sơ của lô).</summary>
    [HttpPost("{id:guid}/undo"), HasPermission(Perms.CatalogImport)]
    public Task<object> Undo(Guid id, ImportUndoRequest req, CancellationToken ct) => svc.UndoAsync(id, req.Reason, req.Force, ct);

    /// <summary>Tệp mẫu để nhập.</summary>
    [HttpGet("template.xlsx"), HasPermission(Perms.CatalogImport)]
    public IActionResult Template() => File(ImportService.Template(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "mau-nhap-ho-so-so-nha.xlsx");

    /// <summary>DM-03: tên đường thô chưa khớp danh mục.</summary>
    [HttpGet("unmatched-streets"), HasPermission(Perms.StreetsManage)]
    public Task<object> Unmatched(CancellationToken ct) => svc.UnmatchedStreetsAsync(ct);

    [HttpPost("reconcile-streets"), HasPermission(Perms.StreetsManage)]
    public Task<object> Reconcile(ReconcileRequest req, CancellationToken ct) => svc.ReconcileAsync(req.Names, req.StreetId, ct);
}
