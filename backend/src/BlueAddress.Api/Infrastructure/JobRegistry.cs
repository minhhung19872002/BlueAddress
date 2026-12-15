using BlueAddress.Infrastructure.Services;
using Hangfire;

namespace BlueAddress.Api.Infrastructure;

public static class JobRegistry
{
    private static readonly TimeZoneInfo Vn = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");

    public static void Register(IRecurringJobManager rec, IConfiguration cfg)
    {
        // §9 rule check every night at 01:00 (Vietnam time); also runnable on demand from /warnings.
        rec.AddOrUpdate<RuleCheckService>("rule-check", s => s.RunAsync(CancellationToken.None), cfg["Jobs:RuleCheckCron"] ?? "0 1 * * *", new RecurringJobOptions { TimeZone = Vn });
        // TB-02 deadlines (tasks, dossiers, manual reminders) every hour.
        // §17.5 daily backup 01:00 (Sunday kept as weekly) + weekly automatic restore test; QT-10 telemetry retention.
        rec.AddOrUpdate<BackupService>("backup", s => s.ScheduledAsync(CancellationToken.None), cfg["Jobs:BackupCron"] ?? "0 1 * * *", new RecurringJobOptions { TimeZone = Vn });
        rec.AddOrUpdate<BackupService>("restore-test", s => s.RestoreTestAsync(CancellationToken.None), cfg["Jobs:RestoreTestCron"] ?? "0 3 * * 0", new RecurringJobOptions { TimeZone = Vn });
        rec.AddOrUpdate<MonitorService>("telemetry-cleanup", s => s.CleanupAsync(CancellationToken.None), "30 2 * * *", new RecurringJobOptions { TimeZone = Vn });
        rec.AddOrUpdate<DeadlineReminderJob>("deadline-reminders", s => s.RunAsync(CancellationToken.None), cfg["Jobs:DeadlineCron"] ?? "5 * * * *", new RecurringJobOptions { TimeZone = Vn });
    }
}
