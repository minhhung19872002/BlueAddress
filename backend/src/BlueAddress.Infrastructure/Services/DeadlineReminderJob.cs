using BlueAddress.Application.Common;
using BlueAddress.Domain;
using BlueAddress.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BlueAddress.Infrastructure.Services;

/// <summary>
/// TB-02: job Hangfire mỗi giờ rà nhiệm vụ hiện trường, hồ sơ hành chính và nhắc việc thủ công sắp đến hạn (24 giờ) hoặc quá hạn,
/// gửi thông báo cho người xử lý và cấp trên (người giao việc). Mỗi đối tượng chỉ nhắc một lần mỗi ngày cho mỗi người.
/// </summary>
public class DeadlineReminderJob(AppDbContext db, INotifier notifier, ILogger<DeadlineReminderJob> log)
{
    private const string Due = "deadline", Overdue = "overdue";

    public async Task<int> RunAsync(CancellationToken ct = default)
    {
        db.EnterSystemScope();
        var now = DateTime.UtcNow;
        var soon = now.AddHours(24);
        var sent = 0;

        // Field tasks: due date is a VN calendar day → deadline = end of that day (23:59 VN).
        var tasks = await db.FieldTasks.AsNoTracking()
            .Where(t => t.DueDate != null && t.Status != FieldTaskStatus.Completed && t.Status != FieldTaskStatus.Submitted)
            .Select(t => new { t.Id, t.DueDate, t.AssigneeUserId, t.CreatedBy, Campaign = t.Campaign!.Name, Zone = t.Zone != null ? t.Zone.Name : null })
            .ToListAsync(ct);
        foreach (var t in tasks)
        {
            var deadline = t.DueDate!.Value.ToDateTime(new TimeOnly(23, 59), DateTimeKind.Utc).AddHours(-7);
            if (deadline > soon) continue;
            var late = deadline < now;
            var what = $"{t.Campaign}{(t.Zone is null ? "" : " – " + t.Zone)}";
            sent += await SendAsync([t.AssigneeUserId], late ? Overdue : Due, $"/tasks/{t.Id}",
                late ? "Nhiệm vụ quá hạn" : "Nhiệm vụ sắp đến hạn", $"{what}: hạn {t.DueDate:dd/MM/yyyy}", now, ct);
            if (late && t.CreatedBy is { } boss && boss != t.AssigneeUserId)
                sent += await SendAsync([boss], Overdue, $"/tasks/{t.Id}", "Nhiệm vụ đã giao bị quá hạn", $"{what}: hạn {t.DueDate:dd/MM/yyyy}", now, ct);
        }

        // Administrative dossiers (HC): handler + receiver.
        var dossiers = await db.AdminDossiers.AsNoTracking()
            .Where(d => d.Status == DossierStatus.Processing && d.DueDate <= soon)
            .Select(d => new { d.Id, d.DossierNo, d.DueDate, d.CurrentAssigneeId, d.CreatedBy, d.ApplicantName }).ToListAsync(ct);
        foreach (var d in dossiers)
        {
            var late = d.DueDate < now;
            var users = new[] { d.CurrentAssigneeId, late ? d.CreatedBy : null }.Where(u => u is not null).Select(u => u!.Value).Distinct().ToList();
            sent += await SendAsync(users, late ? Overdue : Due, $"/dossiers/{d.Id}",
                late ? "Hồ sơ hành chính quá hạn" : "Hồ sơ hành chính sắp đến hạn",
                $"Hồ sơ {d.DossierNo} ({d.ApplicantName}): hạn {d.DueDate.AddHours(7):dd/MM/yyyy HH:mm}", now, ct);
        }

        // Manual reminders (TB-02 thủ công).
        var reminders = await db.Reminders.AsNoTracking().Where(r => !r.IsDone && r.DueAt <= soon)
            .Select(r => new { r.Id, r.UserId, r.CreatedBy, r.Content, r.DueAt }).ToListAsync(ct);
        foreach (var r in reminders)
        {
            var late = r.DueAt < now;
            var users = new[] { (Guid?)r.UserId, late ? r.CreatedBy : null }.Where(u => u is not null).Select(u => u!.Value).Distinct().ToList();
            sent += await SendAsync(users, late ? Overdue : Due, $"/notifications?reminder={r.Id}",
                late ? "Việc nhắc đã quá hạn" : "Việc nhắc sắp đến hạn", $"{r.Content}: hạn {r.DueAt.AddHours(7):dd/MM/yyyy HH:mm}", now, ct);
        }

        if (sent > 0) log.LogInformation("TB-02 deadline job sent {Count} notifications", sent);
        return sent;
    }

    /// <summary>Skips users already notified about the same object and state in the last 23 hours.</summary>
    private async Task<int> SendAsync(List<Guid> users, string type, string link, string title, string body, DateTime now, CancellationToken ct)
    {
        if (users.Count == 0) return 0;
        var since = now.AddHours(-23);
        var already = await db.Notifications.AsNoTracking().Where(n => users.Contains(n.UserId) && n.Link == link && n.Type == type && n.CreatedAt > since)
            .Select(n => n.UserId).ToListAsync(ct);
        var targets = users.Except(already).ToList();
        if (targets.Count == 0) return 0;
        await notifier.NotifyAsync(targets, title, body, link, type, ct);
        return targets.Count;
    }
}
