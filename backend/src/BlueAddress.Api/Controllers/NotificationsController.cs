using BlueAddress.Api.Infrastructure;
using BlueAddress.Application.Common;
using BlueAddress.Domain;
using BlueAddress.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BlueAddress.Api.Controllers;

/// <summary>TB-01 Thông báo — dùng chung cho Web và Mobile.</summary>
[ApiController, Route("api/v1/notifications"), Authorize]
public class NotificationsController(AppDbContext db, ICurrentUser me) : ControllerBase
{
    /// <summary>Số chưa đọc + 15 thông báo mới nhất (chuông thông báo).</summary>
    [HttpGet("summary")]
    public async Task<object> Summary(CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var unread = await db.Notifications.CountAsync(n => n.UserId == uid && !n.IsRead, ct);
        var items = await db.Notifications.AsNoTracking().Where(n => n.UserId == uid).OrderByDescending(n => n.CreatedAt).Take(15).ToListAsync(ct);
        return new { unread, items };
    }

    [HttpGet]
    public async Task<PagedResult<Notification>> List([FromQuery] PageQuery qp, [FromQuery] DateTime? since, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        var s = db.Notifications.AsNoTracking().Where(n => n.UserId == uid);
        if (since is not null) s = s.Where(n => n.CreatedAt > since.Value.ToUniversalTime());
        return await s.OrderByDescending(n => n.CreatedAt).ToPagedAsync(qp, ct);
    }

    [HttpPost("{id:guid}/read")]
    public async Task<IActionResult> Read(Guid id, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        await db.Notifications.Where(n => n.Id == id && n.UserId == uid).ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true), ct);
        return NoContent();
    }

    [HttpPost("read-all")]
    public async Task<IActionResult> ReadAll(CancellationToken ct)
    {
        var uid = me.RequireUserId();
        await db.Notifications.Where(n => n.UserId == uid && !n.IsRead).ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true), ct);
        return NoContent();
    }
}

public record ReminderCreate(Guid UserId, string Content, DateTime DueAt);

/// <summary>TB-02 Nhắc việc thủ công.</summary>
[ApiController, Route("api/v1/reminders"), Authorize]
public class RemindersController(AppDbContext db, ICurrentUser me, INotifier notifier) : ControllerBase
{
    [HttpGet]
    public async Task<object> List(CancellationToken ct)
    {
        var uid = me.RequireUserId();
        return await db.Reminders.AsNoTracking().Where(r => r.UserId == uid || r.CreatedBy == uid).OrderBy(r => r.IsDone).ThenBy(r => r.DueAt)
            .Select(r => new { r.Id, r.Content, r.DueAt, r.IsDone, r.UserId, UserName = db.Users.Where(u => u.Id == r.UserId).Select(u => u.FullName).FirstOrDefault(), r.CreatedAt })
            .Take(200).ToListAsync(ct);
    }

    [HttpPost]
    public async Task<object> Create(ReminderCreate req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Content)) throw new BusinessException("VALIDATION", "Nội dung là bắt buộc");
        var r = new Reminder { UserId = req.UserId, CreatedBy = me.UserId, Content = req.Content.Trim(), DueAt = req.DueAt.ToUniversalTime(), CreatedAt = DateTime.UtcNow };
        db.Reminders.Add(r);
        await db.SaveChangesAsync(ct);
        await notifier.NotifyAsync([req.UserId], "Nhắc việc mới", $"{req.Content} — hạn {req.DueAt.ToUniversalTime().AddHours(7):dd/MM/yyyy HH:mm}", "/notifications", "reminder", ct);
        return new { r.Id };
    }

    [HttpPost("{id:guid}/done")]
    public async Task<IActionResult> Done(Guid id, CancellationToken ct)
    {
        var uid = me.RequireUserId();
        await db.Reminders.Where(r => r.Id == id && (r.UserId == uid || r.CreatedBy == uid)).ExecuteUpdateAsync(s => s.SetProperty(r => r.IsDone, true), ct);
        return NoContent();
    }
}

public record TelemetryItem(string Kind, string? Message, double? ValueMs, string? Url);

/// <summary>QT-10: lỗi JS và thời gian tải bản đồ phía người dùng.</summary>
[ApiController, Route("api/v1/telemetry")]
public class TelemetryController(AppDbContext db, ICurrentUser me) : ControllerBase
{
    [HttpPost, AllowAnonymous, Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("public")]
    public async Task<IActionResult> Post(List<TelemetryItem> items, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        foreach (var i in items.Take(50))
            db.ClientTelemetry.Add(new ClientTelemetry { At = now, Kind = i.Kind switch { "error" => "error", "mapload" or "map_load" => "mapload", "tilefail" or "map_fallback" => "tilefail", _ => "other" }, Message = i.Message is { Length: > 1000 } ? i.Message[..1000] : i.Message,
                ValueMs = i.ValueMs, Url = i.Url, UserAgent = Request.Headers.UserAgent.ToString() is { Length: > 300 } ua ? ua[..300] : Request.Headers.UserAgent.ToString(), UserId = me.UserId });
        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}
