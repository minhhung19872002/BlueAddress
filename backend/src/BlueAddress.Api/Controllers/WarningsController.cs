using BlueAddress.Api.Infrastructure;
using BlueAddress.Domain;
using BlueAddress.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;

namespace BlueAddress.Api.Controllers;

public record WarningHandleRequest(List<Guid> Ids, WarningStatus Status, string? Note);

/// <summary>§9 Cảnh báo trùng số / sai quy tắc.</summary>
[ApiController, Route("api/v1/warnings")]
public class WarningsController(RuleCheckService svc) : ControllerBase
{
    [HttpGet, HasPermission(Perms.HouseView)]
    public Task<object> List([FromQuery] WarningQuery qp, CancellationToken ct) => svc.ListAsync(qp, ct);

    /// <summary>Chạy kiểm tra ngay (bình thường chạy 01:00 hằng đêm).</summary>
    [HttpPost("run"), HasPermission(Perms.HouseUpdate)]
    public Task<object> Run(CancellationToken ct) => svc.RunAsync(ct);

    [HttpPost("handle"), HasPermission(Perms.HouseUpdate)]
    public Task<object> Handle(WarningHandleRequest req, CancellationToken ct) => svc.HandleAsync(req.Ids, req.Status, req.Note, ct);
}
