using BlueAddress.Api.Infrastructure;
using BlueAddress.Application.Features.Plans;
using BlueAddress.Domain;
using Microsoft.AspNetCore.Mvc;

namespace BlueAddress.Api.Controllers;

public record PlanReasonRequest(string Reason);
public record PlanApproveRequest(string? DecisionNo);
public record PlanRemoveItemsRequest(List<Guid> ItemIds);

/// <summary>PA-01..04 Phương án đánh số.</summary>
[ApiController, Route("api/v1/plans")]
public class PlansController(PlanService svc) : ControllerBase
{
    [HttpGet, HasPermission(Perms.PlanView)]
    public Task<object> List([FromQuery] PlanListQuery qp, CancellationToken ct) => svc.ListAsync(qp, ct);

    [HttpGet("{id:guid}"), HasPermission(Perms.PlanView)]
    public Task<object> Get(Guid id, CancellationToken ct) => svc.GetAsync(id, ct);

    [HttpPost, HasPermission(Perms.PlanManage)]
    public async Task<object> Create(PlanInput input, CancellationToken ct) => new { id = await svc.CreateAsync(input, ct) };

    [HttpPut("{id:guid}"), HasPermission(Perms.PlanManage)]
    public async Task<IActionResult> Update(Guid id, PlanInput input, CancellationToken ct) { await svc.UpdateAsync(id, input, ct); return NoContent(); }

    [HttpDelete("{id:guid}"), HasPermission(Perms.PlanManage)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) { await svc.DeleteAsync(id, ct); return NoContent(); }

    /// <summary>PA-02: thêm nhà (tất cả trong phạm vi / theo danh sách / khoanh vùng trên bản đồ).</summary>
    [HttpPost("{id:guid}/houses"), HasPermission(Perms.PlanManage)]
    public Task<object> AddHouses(Guid id, PlanAddHouses req, CancellationToken ct) => svc.AddHousesAsync(id, req, ct);

    [HttpPost("{id:guid}/items/remove"), HasPermission(Perms.PlanManage)]
    public Task<object> RemoveItems(Guid id, PlanRemoveItemsRequest req, CancellationToken ct) => svc.RemoveItemsAsync(id, req.ItemIds, ct);

    [HttpPut("{id:guid}/items/{itemId:guid}"), HasPermission(Perms.PlanManage)]
    public async Task<IActionResult> UpdateItem(Guid id, Guid itemId, PlanItemUpdate req, CancellationToken ct) { await svc.UpdateItemAsync(id, itemId, req, ct); return NoContent(); }

    [HttpPost("{id:guid}/generate"), HasPermission(Perms.PlanManage)]
    public Task<object> Generate(Guid id, CancellationToken ct) => svc.GenerateAsync(id, ct);

    /// <summary>PA-03.</summary>
    [HttpPost("{id:guid}/validate"), HasPermission(Perms.PlanView)]
    public Task<object> Validate(Guid id, CancellationToken ct) => svc.ValidateAsync(id, ct);

    /// <summary>PA-04.</summary>
    [HttpPost("{id:guid}/submit"), HasPermission(Perms.PlanSubmit)]
    public async Task<IActionResult> Submit(Guid id, CancellationToken ct) { await svc.SubmitAsync(id, ct); return NoContent(); }

    [HttpPost("{id:guid}/approve"), HasPermission(Perms.PlanApprove)]
    public Task<object> Approve(Guid id, PlanApproveRequest req, CancellationToken ct) => svc.ApproveAsync(id, req.DecisionNo, ct);

    [HttpPost("{id:guid}/reject"), HasPermission(Perms.PlanApprove)]
    public async Task<IActionResult> Reject(Guid id, PlanReasonRequest req, CancellationToken ct) { await svc.RejectAsync(id, req.Reason, ct); return NoContent(); }
}
